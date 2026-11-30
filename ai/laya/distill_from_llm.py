"""Layer 3 -> Layer 2 Offline Knowledge Distillation Script (LLM Teaching for Laya).

Generates representative RTS game states, computes the deterministic Legal Action Mask,
and distills validated 3-head decisions into `ai/laya/memory.jsonl`.

Usage:
  1) Instant deterministic teacher seed (120 balanced states across all RTS regimes):
     .venv/bin/python ai/laya/distill_from_llm.py --mode seed

  2) Real Teacher LLM distillation (Gemini API or local Ollama):
     .venv/bin/python ai/laya/distill_from_llm.py --mode llm --count 10 --provider gemini
     .venv/bin/python ai/laya/distill_from_llm.py --mode llm --count 10 --provider ollama
"""

from __future__ import annotations

import argparse
import asyncio
import json
import random
import sys
from pathlib import Path
from typing import Any

from dotenv import load_dotenv

LAYA_DIR = Path(__file__).resolve().parent
AI_ROOT = LAYA_DIR.parent
PROJECT_ROOT = AI_ROOT.parent
AGENT_DIR = AI_ROOT / "agent"

load_dotenv(PROJECT_ROOT / ".env")
for p in (LAYA_DIR, AGENT_DIR):
    if str(p) not in sys.path:
        sys.path.insert(0, str(p))

from laya_student import MEMORY_FILE, LayaStudent, extract_state_features  # noqa: E402
from legal_mask import compute_legal_action_mask  # noqa: E402


def sample_representative_state(rng: random.Random, idx: int) -> dict[str, Any]:
    """Generate a realistic fog-of-war-filtered RTS game state covering diverse scenarios."""
    wood = rng.choice([40, 90, 160, 220, 320, 450])
    food = rng.choice([30, 80, 140, 220, 320])
    gold = rng.choice([10, 40, 90, 160, 260])
    pop_cap = rng.choice([10, 16, 22, 50])
    # Include deliberate pop-capped scenarios (~20% of states)
    if idx % 5 == 0:
        pop = pop_cap
    else:
        pop = rng.randint(4, max(4, pop_cap - 2))

    workers = rng.randint(2, 7)
    spearmen = rng.randint(0, 6)
    archers = rng.randint(0, 6)
    cavalry = rng.randint(0, 4)

    buildings = [{"type": "TownCenter", "count": 1}]
    if rng.random() > 0.2:
        buildings.append({"type": "Barracks", "count": 1})
    if rng.random() > 0.5:
        buildings.append({"type": "House", "count": 1})
    unlocked: list[str] = []
    if rng.random() > 0.45:
        unlocked.append("AgeII")
        if rng.random() > 0.5:
            buildings.append({"type": "Stable", "count": 1})

    visible_enemies: list[dict[str, Any]] = []
    events: list[dict[str, Any]] = []
    threat_roll = rng.random()
    if threat_roll < 0.35:
        visible_enemies.append({"type": "Cavalry", "count": rng.randint(2, 5), "zone": "NorthGate"})
        events.append({"type": "UNDER_ATTACK", "zone": "NorthGate", "seconds_ago": rng.randint(3, 20)})
    elif threat_roll < 0.60:
        visible_enemies.append({"type": "Spearman", "count": rng.randint(2, 5), "zone": "Center"})
    elif threat_roll < 0.80:
        visible_enemies.append({"type": "Archer", "count": rng.randint(2, 5), "zone": "NorthGate"})

    return {
        "match_id": f"distill-{idx}",
        "match_session": f"distill-{idx}",
        "resources": {"wood": wood, "food": food, "gold": gold, "population": pop, "population_cap": pop_cap},
        "own_army": [
            {"type": "Worker", "count": workers},
            {"type": "Spearman", "count": spearmen},
            {"type": "Archer", "count": archers},
            {"type": "Cavalry", "count": cavalry},
        ],
        "own_buildings": buildings,
        "visible_enemies": visible_enemies,
        "unlocked_tech": unlocked,
        "recent_events": events,
    }


def rule_teacher_decision(snapshot: dict[str, Any], mask: dict[str, list[str]]) -> dict[str, dict[str, str]]:
    """Domain-expert teacher policy guaranteed to respect the Legal Action Mask."""
    res = snapshot["resources"]
    legal_p = set(mask["production"])
    legal_w = set(mask["workers"])
    legal_a = set(mask["army"])

    enemies = snapshot.get("visible_enemies", [])
    enemy_types = {e["type"].lower(): e["count"] for e in enemies}
    own_mil = sum(u["count"] for u in snapshot["own_army"] if u["type"].lower() != "worker")
    workers = sum(u["count"] for u in snapshot["own_army"] if u["type"].lower() == "worker")
    pop_full = res["population"] >= res["population_cap"]

    # Production head
    if pop_full and "BUILD_HOUSE" in legal_p:
        prod = {"action": "BUILD_HOUSE", "reason": "Population is at its limit; build a House to unlock unit training."}
    elif enemy_types.get("cavalry", 0) > 0 and "TRAIN_SPEARMAN" in legal_p:
        prod = {"action": "TRAIN_SPEARMAN", "reason": "Visible enemy Cavalry detected; Spearmen deal +75% counter damage."}
    elif enemy_types.get("spearman", 0) > 0 and "TRAIN_ARCHER" in legal_p:
        prod = {"action": "TRAIN_ARCHER", "reason": "Visible enemy Spearmen detected; Archers deal +50% counter damage."}
    elif enemy_types.get("archer", 0) > 0 and "TRAIN_CAVALRY" in legal_p:
        prod = {"action": "TRAIN_CAVALRY", "reason": "Visible enemy Archers detected; Cavalry deal +60% counter damage."}
    elif "BUILD_BARRACKS" in legal_p and not any(b["type"] == "Barracks" for b in snapshot["own_buildings"]):
        prod = {"action": "BUILD_BARRACKS", "reason": "Barracks required to train Spearmen and Archers."}
    elif workers < 5 and "TRAIN_WORKER" in legal_p:
        prod = {"action": "TRAIN_WORKER", "reason": "Expand worker economy early to accelerate resource income."}
    elif "RESEARCH_IRON_WEAPONS" in legal_p and own_mil >= 5:
        prod = {"action": "RESEARCH_IRON_WEAPONS", "reason": "Large standing army benefits strongly from +25% Iron Weapons damage."}
    elif "RESEARCH_AGE_II" in legal_p and not enemies:
        prod = {"action": "RESEARCH_AGE_II", "reason": "Safe window to advance to Age II and unlock Stable/Cavalry."}
    elif "RESEARCH_WHEELBARROW" in legal_p and workers >= 4 and not enemies:
        prod = {"action": "RESEARCH_WHEELBARROW", "reason": "Boost worker gathering efficiency by +35%."}
    elif "TRAIN_SPEARMAN" in legal_p:
        prod = {"action": "TRAIN_SPEARMAN", "reason": "Build cost-efficient frontline infantry."}
    else:
        prod = {"action": "NONE", "reason": "Save resources for upcoming production or technology."}

    # Workers head
    if "FLEE_TO_BASE" in legal_w and own_mil < 2 and enemies:
        w_dec = {"action": "FLEE_TO_BASE", "reason": "Enemy threat nearby with insufficient defenders; shelter workers."}
    elif prod["action"].startswith("BUILD_") and "BUILD" in legal_w:
        w_dec = {"action": "BUILD", "reason": f"Assign worker to construct {prod['action']}."}
    elif res["wood"] < 120 and "GATHER_WOOD" in legal_w:
        w_dec = {"action": "GATHER_WOOD", "reason": "Wood reserve is low for Houses, Barracks, and Archers."}
    elif res["food"] < 140 and "GATHER_FOOD" in legal_w:
        w_dec = {"action": "GATHER_FOOD", "reason": "Food reserve is needed for continuous unit training."}
    elif "GATHER_GOLD" in legal_w:
        w_dec = {"action": "GATHER_GOLD", "reason": "Accumulate gold for military units and Age II / Iron Weapons."}
    else:
        w_dec = {"action": mask["workers"][0], "reason": "Maintain resource income."}

    # Army head
    enemy_total = sum(enemy_types.values())
    if enemy_total > 0 and own_mil >= enemy_total and "ATTACK" in legal_a:
        a_dec = {"action": "ATTACK", "reason": "Local army outnumbers visible enemy group; engage decisively."}
    elif enemy_total > 0 and own_mil >= 2 and "DEFEND_BASE" in legal_a:
        a_dec = {"action": "DEFEND_BASE", "reason": "Intercept visible enemy threat near our base perimeter."}
    elif enemy_total > 0 and "RETREAT" in legal_a:
        a_dec = {"action": "RETREAT", "reason": "Outnumbered; fall back to base until reinforcements train."}
    elif own_mil >= 4 and "SCOUT" in legal_a:
        a_dec = {"action": "SCOUT", "reason": "No enemies visible; scout map center to expand fog-of-war vision."}
    else:
        a_dec = {"action": "HOLD", "reason": "Hold defensive position while building army strength."}

    return {"production": prod, "workers": w_dec, "army": a_dec}


async def distill_with_llm(count: int, provider: str | None) -> int:
    from llm_adapters import create_llm_adapter

    adapter = create_llm_adapter(provider)
    rng = random.Random(2026)
    saved = 0
    MEMORY_FILE.parent.mkdir(parents=True, exist_ok=True)

    sys_prompt = (
        "You are an offline RTS Teacher LLM distilling decisions for Laya (a fast kNN student). "
        "Choose EXACTLY ONE action from EACH provided legal_mask list (production, workers, army). "
        "Return ONLY valid JSON: "
        '{"production":{"action":"...","reason":"..."},"workers":{"action":"...","reason":"..."},"army":{"action":"...","reason":"..."}}'
    )

    with MEMORY_FILE.open("a", encoding="utf-8") as f:
        for i in range(count):
            snap = sample_representative_state(rng, 1000 + i)
            mask = compute_legal_action_mask(snap)
            user_msg = json.dumps({"state": snap, "legal_mask": mask}, ensure_ascii=False)
            resp = await adapter.generate(
                messages=[{"role": "user", "content": user_msg}],
                tools=[],
                system_instruction=sys_prompt,
                force_json=True,
            )
            try:
                dec = json.loads(resp.text)
                # Strict legal-mask validation before storing in student memory
                valid = all(
                    dec.get(h, {}).get("action") in mask[h]
                    for h in ("production", "workers", "army")
                )
                if not valid:
                    continue
                rec = {
                    "source": f"teacher_llm:{adapter.provider_name}/{adapter.model_name}",
                    "features": extract_state_features(snap).tolist(),
                    "decision": dec,
                }
                f.write(json.dumps(rec, ensure_ascii=False) + "\n")
                saved += 1
                print(f"  [LLM distilled {saved}/{count}] prod={dec['production']['action']} army={dec['army']['action']}")
            except Exception as exc:
                print(f"  [skip {i}] parse/validation failed: {exc}")
    return saved


def seed_memory(count: int = 120) -> int:
    rng = random.Random(377)
    MEMORY_FILE.parent.mkdir(parents=True, exist_ok=True)
    with MEMORY_FILE.open("w", encoding="utf-8") as f:
        for i in range(count):
            snap = sample_representative_state(rng, i)
            mask = compute_legal_action_mask(snap)
            dec = rule_teacher_decision(snap, mask)
            rec = {
                "source": "teacher_seed_v1",
                "features": extract_state_features(snap).tolist(),
                "decision": dec,
            }
            f.write(json.dumps(rec, ensure_ascii=False) + "\n")
    return count


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--mode", choices=["seed", "llm"], default="seed")
    parser.add_argument("--count", type=int, default=120)
    parser.add_argument("--provider", default=None)
    args = parser.parse_args()

    if args.mode == "seed":
        n = seed_memory(args.count)
        print(f"Seeded {n} validated teacher records into {MEMORY_FILE}")
    else:
        n = asyncio.run(distill_with_llm(args.count, args.provider))
        print(f"Distilled {n} validated LLM teacher records into {MEMORY_FILE}")

    student = LayaStudent()
    sample = sample_representative_state(random.Random(99), 0)  # pop-capped test
    out = student.recommend(sample)
    print(f"Sample Laya inference latency: {out['latency_ms']} ms | decision: {out['decision']}")
