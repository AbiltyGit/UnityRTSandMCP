"""Layer 2: Laya Fast Local Student (Masked 3-Head kNN Voting in <10 ms).

Uses offline LLM-distilled examples in `ai/laya/memory.jsonl` to vote
independently on each factorized head (production, workers, army),
strictly constrained by the deterministic Legal Action Mask.
"""

from __future__ import annotations

import json
import time
from pathlib import Path
from typing import Any

import numpy as np

from legal_mask import compute_legal_action_mask, factorized_to_action_plan

LAYA_DIR = Path(__file__).resolve().parent
MEMORY_FILE = LAYA_DIR / "memory.jsonl"


def extract_state_features(snapshot: dict[str, Any]) -> np.ndarray:
    """Convert an AiSafeSnapshot into a normalized 16-dimensional feature vector."""
    res = snapshot.get("resources", {})
    wood = min(int(res.get("wood", 0)), 1000) / 1000.0
    food = min(int(res.get("food", 0)), 1000) / 1000.0
    gold = min(int(res.get("gold", 0)), 1000) / 1000.0
    pop = int(res.get("population", 0))
    pop_cap = max(1, int(res.get("population_cap", 10)))
    pop_ratio = min(pop / pop_cap, 1.0)
    pop_full = 1.0 if pop >= pop_cap else 0.0

    army_counts = {"worker": 0, "spearman": 0, "archer": 0, "cavalry": 0}
    for u in snapshot.get("own_army", []):
        k = str(u.get("type", "")).lower()
        if k in army_counts:
            army_counts[k] += int(u.get("count", 0))

    enemy_counts = {"cavalry": 0, "archer": 0, "spearman": 0, "total": 0}
    for e in snapshot.get("visible_enemies", []):
        k = str(e.get("type", "")).lower()
        c = int(e.get("count", 0))
        enemy_counts["total"] += c
        if k in enemy_counts:
            enemy_counts[k] += c

    buildings = {str(b.get("type", "")).lower() for b in snapshot.get("own_buildings", []) if int(b.get("count", 0)) > 0}
    unlocked = {str(t).lower() for t in snapshot.get("unlocked_tech", [])}
    under_attack = 1.0 if any(str(ev.get("type", "")).upper() == "UNDER_ATTACK" for ev in snapshot.get("recent_events", [])) else 0.0

    return np.array(
        [
            wood,
            food,
            gold,
            pop_ratio,
            pop_full,
            min(army_counts["worker"], 12) / 12.0,
            min(army_counts["spearman"], 12) / 12.0,
            min(army_counts["archer"], 12) / 12.0,
            min(army_counts["cavalry"], 12) / 12.0,
            min(enemy_counts["cavalry"], 10) / 10.0,
            min(enemy_counts["archer"], 10) / 10.0,
            min(enemy_counts["spearman"], 10) / 10.0,
            1.0 if "barracks" in buildings else 0.0,
            1.0 if "stable" in buildings else 0.0,
            1.0 if "ageii" in unlocked else 0.0,
            under_attack,
        ],
        dtype=np.float32,
    )


class LayaStudent:
    """Fast kNN student over LLM-distilled memory with hard legal-action masking."""

    def __init__(self, memory_file: Path = MEMORY_FILE, k: int = 5) -> None:
        self.memory_file = memory_file
        self.k = k
        self.records: list[dict[str, Any]] = []
        self.feature_matrix: np.ndarray | None = None
        self.reload()

    def reload(self) -> None:
        self.records = []
        if not self.memory_file.exists():
            self.feature_matrix = None
            return
        feats: list[np.ndarray] = []
        for line in self.memory_file.read_text(encoding="utf-8").splitlines():
            if not line.strip():
                continue
            rec = json.loads(line)
            self.records.append(rec)
            feats.append(np.array(rec["features"], dtype=np.float32))
        self.feature_matrix = np.vstack(feats) if feats else None

    def recommend(self, snapshot: dict[str, Any]) -> dict[str, Any]:
        t0 = time.perf_counter()
        legal_mask = compute_legal_action_mask(snapshot)
        q_feat = extract_state_features(snapshot)

        if self.feature_matrix is None or len(self.records) == 0:
            # Safe fallback if memory has not been distilled yet
            factorized = {
                "production": {"action": legal_mask["production"][0], "reason": "Fallback legal production action."},
                "workers": {"action": legal_mask["workers"][0], "reason": "Fallback legal worker action."},
                "army": {"action": legal_mask["army"][0], "reason": "Fallback legal army posture."},
            }
            conf = 0.5
            k_used = 0
        else:
            dists = np.linalg.norm(self.feature_matrix - q_feat, axis=1)
            k_used = min(self.k, len(self.records))
            top_idx = np.argsort(dists)[:k_used]
            weights = 1.0 / (dists[top_idx] + 0.05)

            factorized = {}
            head_confs: list[float] = []
            for head in ("production", "workers", "army"):
                allowed = set(legal_mask[head])
                votes: dict[str, float] = {}
                best_reason: dict[str, tuple[float, str]] = {}

                for idx, w in zip(top_idx, weights):
                    dec = self.records[int(idx)]["decision"].get(head, {})
                    act = dec.get("action", "NONE")
                    if act not in allowed:
                        continue
                    votes[act] = votes.get(act, 0.0) + float(w)
                    reason = dec.get("reason", "Distilled from teacher LLM.")
                    if act not in best_reason or float(w) > best_reason[act][0]:
                        best_reason[act] = (float(w), reason)

                if votes:
                    winner = max(votes.items(), key=lambda kv: kv[1])[0]
                    total_w = sum(votes.values())
                    head_confs.append(votes[winner] / max(total_w, 1e-6))
                    factorized[head] = {"action": winner, "reason": best_reason[winner][1]}
                else:
                    fallback = legal_mask[head][0]
                    head_confs.append(0.6)
                    factorized[head] = {
                        "action": fallback,
                        "reason": f"Selected legal fallback ({fallback}) after masking illegal neighbors.",
                    }
            conf = sum(head_confs) / max(1, len(head_confs))

        action_plan = factorized_to_action_plan(factorized, snapshot, confidence=conf)
        elapsed_ms = round((time.perf_counter() - t0) * 1000.0, 2)
        return {
            "layer": "Laya-kNN-Student",
            "latency_ms": elapsed_ms,
            "memory_size": len(self.records),
            "k_neighbors": k_used,
            "legal_mask": legal_mask,
            "decision": factorized,
            "action_plan": action_plan,
        }
