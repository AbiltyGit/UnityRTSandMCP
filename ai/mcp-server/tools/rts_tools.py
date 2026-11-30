"""Deterministic implementations of the 7 custom RTS MCP tools."""

from __future__ import annotations

import json
import sys
import time
from pathlib import Path
from typing import Any

AI_ROOT = Path(__file__).resolve().parents[2]
MCP_ROOT = Path(__file__).resolve().parents[1]
if str(AI_ROOT) not in sys.path:
    sys.path.insert(0, str(AI_ROOT))
if str(MCP_ROOT) not in sys.path:
    sys.path.insert(0, str(MCP_ROOT))

from rag.build_index import KNOWLEDGE_DIR, KnowledgeIndex  # noqa: E402
from state_store import SessionStateStore, log_tool_call  # noqa: E402

LAYA_DIR = AI_ROOT / "laya"
if str(LAYA_DIR) not in sys.path:
    sys.path.insert(0, str(LAYA_DIR))
from legal_mask import compute_legal_action_mask  # noqa: E402

BUILDING_COSTS: dict[str, dict[str, int]] = {
    "barracks": {"wood": 150, "food": 0, "gold": 0},
    "stable": {"wood": 180, "food": 0, "gold": 50},
    "house": {"wood": 80, "food": 0, "gold": 0},
    "towncenter": {"wood": 350, "food": 0, "gold": 150},
}


def _load_cost_tables() -> tuple[dict[str, dict[str, Any]], dict[str, dict[str, Any]]]:
    units: dict[str, dict[str, Any]] = {}
    techs: dict[str, dict[str, Any]] = {}
    units_file = KNOWLEDGE_DIR / "units.json"
    if units_file.exists():
        for u in json.loads(units_file.read_text(encoding="utf-8")):
            units[u["name"].lower()] = u
    tech_file = KNOWLEDGE_DIR / "technologies.json"
    if tech_file.exists():
        for t in json.loads(tech_file.read_text(encoding="utf-8")):
            techs[t["name"].lower()] = t
    return units, techs


class RTSToolKit:
    """Encapsulates all 7 MCP tools with strict input validation and audit logging."""

    def __init__(
        self,
        store: SessionStateStore | None = None,
        knowledge_index: KnowledgeIndex | None = None,
    ) -> None:
        self.store = store or SessionStateStore()
        self.knowledge_index = knowledge_index or KnowledgeIndex()
        self.units_table, self.techs_table = _load_cost_tables()

    def _run_logged(
        self,
        tool_name: str,
        arguments: dict[str, Any],
        fn,
    ) -> dict[str, Any]:
        t0 = time.perf_counter()
        snap = self.store.load_snapshot()
        session_id = str(snap.get("match_session", "unknown"))
        try:
            result = fn(snap)
            elapsed_ms = (time.perf_counter() - t0) * 1000.0
            count = result.get("_result_count", 1) if isinstance(result, dict) else len(result)
            if isinstance(result, dict):
                result.pop("_result_count", None)
            log_tool_call(tool_name, session_id, elapsed_ms, "OK", count, arguments=arguments)
            return result
        except ValueError as exc:
            elapsed_ms = (time.perf_counter() - t0) * 1000.0
            log_tool_call(
                tool_name,
                session_id,
                elapsed_ms,
                "VALIDATION_ERROR",
                0,
                arguments=arguments,
                error=str(exc),
            )
            return {"error": str(exc), "status": "VALIDATION_ERROR"}
        except Exception as exc:
            elapsed_ms = (time.perf_counter() - t0) * 1000.0
            log_tool_call(
                tool_name,
                session_id,
                elapsed_ms,
                "ERROR",
                0,
                arguments=arguments,
                error=str(exc),
            )
            return {"error": f"Internal tool error: {exc}", "status": "ERROR"}

    def get_player_resources(self) -> dict[str, Any]:
        def _impl(snap: dict[str, Any]) -> dict[str, Any]:
            res = snap.get("resources", {})
            return {
                "match_id": snap.get("match_id"),
                "wood": int(res.get("wood", 0)),
                "food": int(res.get("food", 0)),
                "gold": int(res.get("gold", 0)),
                "population": int(res.get("population", 0)),
                "population_cap": int(res.get("population_cap", 10)),
                "_result_count": 1,
            }

        return self._run_logged("get_player_resources", {}, _impl)

    def get_army_status(self) -> dict[str, Any]:
        def _impl(snap: dict[str, Any]) -> dict[str, Any]:
            army = snap.get("own_army", [])
            buildings = snap.get("own_buildings", [])
            military_count = sum(
                int(u.get("count", 0))
                for u in army
                if str(u.get("type", "")).lower() != "worker"
            )
            return {
                "own_army": army,
                "own_buildings": buildings,
                "total_military_units": military_count,
                "_result_count": len(army),
            }

        return self._run_logged("get_army_status", {}, _impl)

    def get_visible_enemies(self) -> dict[str, Any]:
        def _impl(snap: dict[str, Any]) -> dict[str, Any]:
            visible = snap.get("visible_enemies", [])
            return {
                "visible_enemies": visible,
                "visible_group_count": len(visible),
                "fog_of_war_enforced": True,
                "note": "Only enemy units currently inside player vision are returned.",
                "_result_count": len(visible),
            }

        return self._run_logged("get_visible_enemies", {}, _impl)

    def get_technology_status(self) -> dict[str, Any]:
        def _impl(snap: dict[str, Any]) -> dict[str, Any]:
            unlocked = [str(t) for t in snap.get("unlocked_tech", [])]
            unlocked_lower = {t.lower() for t in unlocked}
            available: list[str] = []
            for key, tech in self.techs_table.items():
                if key in unlocked_lower:
                    continue
                prereqs = [p.lower() for p in tech.get("prerequisite", [])]
                if all(p in unlocked_lower for p in prereqs):
                    available.append(tech["name"])
            return {
                "unlocked_tech": unlocked,
                "available_to_research": available,
                "_result_count": len(unlocked),
            }

        return self._run_logged("get_technology_status", {}, _impl)

    def estimate_plan_cost(self, items: list[dict[str, Any]]) -> dict[str, Any]:
        def _impl(snap: dict[str, Any]) -> dict[str, Any]:
            if not isinstance(items, list) or len(items) == 0:
                raise ValueError("items must be a non-empty list of {kind, id, count} objects.")
            if len(items) > 10:
                raise ValueError("At most 10 items may be estimated in a single call.")

            total = {"wood": 0, "food": 0, "gold": 0}
            pop_needed = 0
            breakdown: list[dict[str, Any]] = []

            for raw in items:
                if not isinstance(raw, dict):
                    raise ValueError("Each item must be a dict with kind, id, and count.")
                kind = str(raw.get("kind", "")).strip().lower()
                item_id = str(raw.get("id", "")).strip().lower()
                count = raw.get("count", 1)
                if not isinstance(count, int) or count < 1 or count > 20:
                    raise ValueError(f"Invalid count '{count}' for '{item_id}': must be integer in [1, 20].")

                if kind == "unit":
                    if item_id not in self.units_table:
                        raise ValueError(f"Unknown unit id: '{item_id}'.")
                    rec = self.units_table[item_id]
                    cost = rec["cost"]
                    pop_needed += int(rec.get("population_cost", 1)) * count
                elif kind == "building":
                    if item_id not in BUILDING_COSTS:
                        raise ValueError(f"Unknown building id: '{item_id}'.")
                    cost = BUILDING_COSTS[item_id]
                elif kind == "technology":
                    if item_id not in self.techs_table:
                        raise ValueError(f"Unknown technology id: '{item_id}'.")
                    if count != 1:
                        raise ValueError("Technology count must be 1.")
                    cost = self.techs_table[item_id]["cost"]
                else:
                    raise ValueError(f"Unknown kind '{kind}': allowed values are unit, building, technology.")

                item_total = {k: int(cost.get(k, 0)) * count for k in ("wood", "food", "gold")}
                for k in total:
                    total[k] += item_total[k]
                breakdown.append({"kind": kind, "id": item_id, "count": count, "cost": item_total})

            res = snap.get("resources", {})
            available = {
                "wood": int(res.get("wood", 0)),
                "food": int(res.get("food", 0)),
                "gold": int(res.get("gold", 0)),
            }
            shortage = {
                k: total[k] - available[k]
                for k in ("wood", "food", "gold")
                if total[k] > available[k]
            }
            pop_avail = int(res.get("population_cap", 10)) - int(res.get("population", 0))
            pop_ok = pop_needed <= pop_avail
            return {
                "total": total,
                "available": available,
                "affordable": len(shortage) == 0 and pop_ok,
                "shortage": shortage,
                "population_needed": pop_needed,
                "population_available": pop_avail,
                "population_ok": pop_ok,
                "breakdown": breakdown,
                "_result_count": len(breakdown),
            }

        return self._run_logged("estimate_plan_cost", {"items": items}, _impl)

    def search_game_knowledge(self, query: str, top_k: int = 3) -> dict[str, Any]:
        def _impl(_snap: dict[str, Any]) -> dict[str, Any]:
            if not isinstance(query, str) or not query.strip():
                raise ValueError("query must be a non-empty string.")
            if len(query) > 300:
                raise ValueError("query exceeds maximum length of 300 characters.")
            if not isinstance(top_k, int) or top_k < 1 or top_k > 5:
                raise ValueError("top_k must be an integer between 1 and 5.")
            hits = self.knowledge_index.search(query.strip(), top_k=top_k)
            records = [
                {
                    "source_id": h.id,
                    "kind": h.kind,
                    "title": h.title,
                    "score": h.score,
                    "text": h.text,
                }
                for h in hits
            ]
            return {"query": query.strip(), "results": records, "_result_count": len(records)}

        return self._run_logged(
            "search_game_knowledge", {"query": query, "top_k": top_k}, _impl
        )

    def get_recent_events(self, seconds: int = 30) -> dict[str, Any]:
        def _impl(snap: dict[str, Any]) -> dict[str, Any]:
            if not isinstance(seconds, int) or seconds < 1 or seconds > 300:
                raise ValueError("seconds must be an integer between 1 and 300.")
            events = [
                ev
                for ev in snap.get("recent_events", [])
                if int(ev.get("seconds_ago", 0)) <= seconds
            ]
            return {
                "window_seconds": seconds,
                "events": events,
                "_result_count": len(events),
            }

        return self._run_logged("get_recent_events", {"seconds": seconds}, _impl)

    def get_legal_actions(self) -> dict[str, Any]:
        def _impl(snap: dict[str, Any]) -> dict[str, Any]:
            mask = compute_legal_action_mask(snap)
            total = sum(len(v) for v in mask.values())
            return {
                "legal_action_mask": mask,
                "note": "Only actions listed here are currently legal under resources, pop cap, buildings, and tech.",
                "_result_count": total,
            }

        return self._run_logged("get_legal_actions", {}, _impl)
