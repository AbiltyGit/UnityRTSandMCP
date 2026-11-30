"""Layer 1: Deterministic Legal Action Mask & Factorized 3-Head Action Space.

Implements the instructor's recommended Three-Layer RTS Decision Architecture:
  - Production head: TRAIN_*, BUILD_*, RESEARCH_*, NONE
  - Workers head:    GATHER_FOOD, GATHER_WOOD, GATHER_GOLD, BUILD, FLEE_TO_BASE
  - Army head:       ATTACK, DEFEND_BASE, RETREAT, SCOUT, HOLD

Before every decision, illegal actions (e.g., training units at pop cap 50/50,
missing Barracks/Stable/AgeII, insufficient resources) are masked out so
recommending an illegal action is mathematically impossible.
"""

from __future__ import annotations

from typing import Any

PRODUCTION_RULES: dict[str, dict[str, Any]] = {
    "TRAIN_WORKER": {"wood": 0, "food": 50, "gold": 0, "pop": 1, "building": "towncenter", "tech": None},
    "TRAIN_SPEARMAN": {"wood": 0, "food": 60, "gold": 20, "pop": 1, "building": "barracks", "tech": None},
    "TRAIN_ARCHER": {"wood": 50, "food": 30, "gold": 25, "pop": 1, "building": "barracks", "tech": None},
    "TRAIN_CAVALRY": {"wood": 0, "food": 80, "gold": 60, "pop": 2, "building": "stable", "tech": "ageii"},
    "BUILD_HOUSE": {"wood": 80, "food": 0, "gold": 0, "pop": 0, "building": None, "tech": None},
    "BUILD_BARRACKS": {"wood": 150, "food": 0, "gold": 0, "pop": 0, "building": None, "tech": None},
    "BUILD_STABLE": {"wood": 180, "food": 0, "gold": 50, "pop": 0, "building": None, "tech": "ageii"},
    "RESEARCH_AGE_II": {"wood": 150, "food": 200, "gold": 100, "pop": 0, "building": "towncenter", "tech": None, "unlocks": "ageii"},
    "RESEARCH_IRON_WEAPONS": {"wood": 50, "food": 100, "gold": 150, "pop": 0, "building": "barracks", "tech": "ageii", "unlocks": "ironweapons"},
    "RESEARCH_WHEELBARROW": {"wood": 100, "food": 120, "gold": 0, "pop": 0, "building": "towncenter", "tech": None, "unlocks": "wheelbarrow"},
}


def compute_legal_action_mask(snapshot: dict[str, Any]) -> dict[str, list[str]]:
    """Return the exact list of currently legal actions for each of the 3 factorized heads."""
    res = snapshot.get("resources", {})
    wood = int(res.get("wood", 0))
    food = int(res.get("food", 0))
    gold = int(res.get("gold", 0))
    pop = int(res.get("population", 0))
    pop_cap = int(res.get("population_cap", 10))

    buildings = {str(b.get("type", "")).lower() for b in snapshot.get("own_buildings", []) if int(b.get("count", 0)) > 0}
    unlocked = {str(t).lower() for t in snapshot.get("unlocked_tech", [])}
    army = snapshot.get("own_army", [])
    visible_enemies = snapshot.get("visible_enemies", [])
    events = snapshot.get("recent_events", [])

    worker_count = sum(int(u.get("count", 0)) for u in army if str(u.get("type", "")).lower() == "worker")
    military_count = sum(int(u.get("count", 0)) for u in army if str(u.get("type", "")).lower() != "worker")
    under_attack = any(str(e.get("type", "")).upper() == "UNDER_ATTACK" for e in events)

    # 1. Production Head
    legal_prod: list[str] = []
    for action_name, req in PRODUCTION_RULES.items():
        if req["wood"] > wood or req["food"] > food or req["gold"] > gold:
            continue
        if req["pop"] > 0 and (pop + req["pop"] > pop_cap):
            continue
        if req["building"] and req["building"] not in buildings:
            continue
        if req["tech"] and req["tech"] not in unlocked:
            continue
        if req.get("unlocks") and req["unlocks"] in unlocked:
            continue
        if action_name == "BUILD_HOUSE" and pop_cap >= 50:
            continue
        legal_prod.append(action_name)
    legal_prod.append("NONE")

    # 2. Workers Head
    legal_workers: list[str] = []
    if worker_count > 0:
        legal_workers.extend(["GATHER_FOOD", "GATHER_WOOD", "GATHER_GOLD"])
        if any(a.startswith("BUILD_") for a in legal_prod):
            legal_workers.append("BUILD")
        if under_attack or len(visible_enemies) > 0:
            legal_workers.append("FLEE_TO_BASE")
    else:
        legal_workers.append("NONE")

    # 3. Army Head
    legal_army: list[str] = ["HOLD"]
    if military_count > 0:
        legal_army.extend(["SCOUT", "DEFEND_BASE"])
        if len(visible_enemies) > 0:
            legal_army.extend(["ATTACK", "RETREAT"])

    return {
        "production": legal_prod,
        "workers": legal_workers,
        "army": legal_army,
    }


def factorized_to_action_plan(
    factorized: dict[str, dict[str, str]],
    snapshot: dict[str, Any],
    confidence: float = 0.85,
) -> dict[str, Any]:
    """Deterministically fill target/zone parameters and convert 3-head decision into RTSActionPlan."""
    actions: list[dict[str, Any]] = []
    prod = factorized.get("production", {})
    prod_act = prod.get("action", "NONE")
    prod_reason = prod.get("reason", "Selected by Laya kNN over legal actions.")[:240]

    prod_map: dict[str, dict[str, Any]] = {
        "TRAIN_WORKER": {"action_type": "TRAIN_UNIT", "unit_type": "Worker", "count": 1},
        "TRAIN_SPEARMAN": {"action_type": "TRAIN_UNIT", "unit_type": "Spearman", "count": 1},
        "TRAIN_ARCHER": {"action_type": "TRAIN_UNIT", "unit_type": "Archer", "count": 1},
        "TRAIN_CAVALRY": {"action_type": "TRAIN_UNIT", "unit_type": "Cavalry", "count": 1},
        "BUILD_HOUSE": {"action_type": "BUILD", "building_type": "House", "count": 1, "target_zone": "Base"},
        "BUILD_BARRACKS": {"action_type": "BUILD", "building_type": "Barracks", "count": 1, "target_zone": "Base"},
        "BUILD_STABLE": {"action_type": "BUILD", "building_type": "Stable", "count": 1, "target_zone": "Base"},
        "RESEARCH_AGE_II": {"action_type": "RESEARCH", "tech_name": "AgeII"},
        "RESEARCH_IRON_WEAPONS": {"action_type": "RESEARCH", "tech_name": "IronWeapons"},
        "RESEARCH_WHEELBARROW": {"action_type": "RESEARCH", "tech_name": "Wheelbarrow"},
    }
    if prod_act in prod_map:
        entry = dict(prod_map[prod_act])
        entry["reason"] = prod_reason
        actions.append(entry)

    army = factorized.get("army", {})
    army_act = army.get("action", "HOLD")
    army_reason = army.get("reason", "Army posture selected by Laya kNN.")[:240]
    visible_enemies = snapshot.get("visible_enemies", [])
    threat_zone = visible_enemies[0].get("zone", "NorthGate") if visible_enemies else "Center"

    if army_act == "DEFEND_BASE":
        actions.append({"action_type": "MOVE_GROUP", "target_zone": threat_zone, "reason": army_reason})
    elif army_act == "ATTACK":
        actions.append({"action_type": "MOVE_GROUP", "target_zone": threat_zone, "reason": army_reason})
    elif army_act == "RETREAT":
        actions.append({"action_type": "MOVE_GROUP", "target_zone": "Base", "reason": army_reason})
    elif army_act == "SCOUT":
        actions.append({"action_type": "MOVE_GROUP", "target_zone": "Center", "reason": army_reason})

    workers = factorized.get("workers", {})
    summary = (
        f"[Laya Instant] Prod: {prod_act} ({prod_reason}) | "
        f"Workers: {workers.get('action', 'NONE')} | Army: {army_act}"
    )[:395]

    return {
        "summary": summary,
        "confidence": round(float(confidence), 3),
        "actions": actions,
    }
