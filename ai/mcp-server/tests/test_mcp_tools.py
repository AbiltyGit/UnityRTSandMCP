"""Unit & MCP stdio integration tests for the 7 custom RTS MCP tools."""

from __future__ import annotations

import json
import sys
from pathlib import Path

import pytest

MCP_ROOT = Path(__file__).resolve().parents[1]
if str(MCP_ROOT) not in sys.path:
    sys.path.insert(0, str(MCP_ROOT))

from state_store import SessionStateStore  # noqa: E402
from tools.rts_tools import RTSToolKit  # noqa: E402


@pytest.fixture()
def toolkit(tmp_path: Path) -> RTSToolKit:
    store = SessionStateStore(state_file=tmp_path / "session.json")
    store.save_snapshot(
        {
            "match_id": "test-match-1",
            "match_session": "test-session-1",
            "resources": {
                "wood": 300,
                "food": 180,
                "gold": 250,
                "population": 8,
                "population_cap": 16,
            },
            "own_army": [
                {"type": "Spearman", "count": 3},
                {"type": "Archer", "count": 5},
            ],
            "own_buildings": [
                {"type": "TownCenter", "count": 1},
                {"type": "Barracks", "count": 1},
            ],
            "visible_enemies": [
                {"type": "Cavalry", "count": 4, "zone": "NorthGate"}
            ],
            "unlocked_tech": ["AgeII"],
            "recent_events": [
                {"type": "UNDER_ATTACK", "zone": "NorthGate", "seconds_ago": 8},
                {"type": "WORKER_TRAINED", "zone": "Base", "seconds_ago": 95},
            ],
            # Attempt to sneak forbidden hidden data into the store:
            "hidden_enemies": [{"type": "Catapult", "count": 9, "zone": "SecretBase"}],
            "opponent_economy": {"gold": 9999},
            "api_key": "SHOULD_BE_STRIPPED",
        }
    )
    return RTSToolKit(store=store)


def test_fog_of_war_stripping(toolkit: RTSToolKit) -> None:
    snap = toolkit.store.load_snapshot()
    assert "hidden_enemies" not in snap
    assert "opponent_economy" not in snap
    assert "api_key" not in snap
    enemies = toolkit.get_visible_enemies()
    assert enemies["fog_of_war_enforced"] is True
    assert len(enemies["visible_enemies"]) == 1
    assert enemies["visible_enemies"][0]["type"] == "Cavalry"


def test_live_state_tools_valid(toolkit: RTSToolKit) -> None:
    res = toolkit.get_player_resources()
    assert res["wood"] == 300 and res["food"] == 180 and res["gold"] == 250

    army = toolkit.get_army_status()
    assert army["total_military_units"] == 8

    tech = toolkit.get_technology_status()
    assert "AgeII" in tech["unlocked_tech"]
    assert "IronWeapons" in tech["available_to_research"]

    events = toolkit.get_recent_events(seconds=30)
    assert len(events["events"]) == 1
    assert events["events"][0]["type"] == "UNDER_ATTACK"


def test_estimate_plan_cost_valid_and_invalid(toolkit: RTSToolKit) -> None:
    # 5 Spearmen = 300 food, 100 gold -> not affordable (only 180 food)
    res = toolkit.estimate_plan_cost([{"kind": "unit", "id": "Spearman", "count": 5}])
    assert res["affordable"] is False
    assert res["shortage"]["food"] == 120

    # Invalid negative count
    bad_count = toolkit.estimate_plan_cost([{"kind": "unit", "id": "Spearman", "count": -3}])
    assert bad_count["status"] == "VALIDATION_ERROR"

    # Unknown unit type
    bad_unit = toolkit.estimate_plan_cost([{"kind": "unit", "id": "Dragon", "count": 1}])
    assert bad_unit["status"] == "VALIDATION_ERROR"


def test_rag_tool_valid_and_invalid(toolkit: RTSToolKit) -> None:
    hits = toolkit.search_game_knowledge("counter cavalry", top_k=3)
    assert len(hits["results"]) >= 1
    source_ids = [r["source_id"] for r in hits["results"]]
    assert any("cavalry" in s or "spearman" in s or "combat" in s for s in source_ids)

    bad = toolkit.search_game_knowledge("", top_k=3)
    assert bad["status"] == "VALIDATION_ERROR"

    bad_k = toolkit.search_game_knowledge("cavalry", top_k=99)
    assert bad_k["status"] == "VALIDATION_ERROR"


def test_recent_events_invalid_window(toolkit: RTSToolKit) -> None:
    bad = toolkit.get_recent_events(seconds=-5)
    assert bad["status"] == "VALIDATION_ERROR"


@pytest.mark.anyio
async def test_mcp_stdio_roundtrip() -> None:
    """Verify real MCP protocol handshake, tool discovery, and tool invocation over stdio."""
    from mcp import ClientSession, StdioServerParameters
    from mcp.client.stdio import stdio_client

    server_script = str(MCP_ROOT / "server.py")
    params = StdioServerParameters(command=sys.executable, args=[server_script])
    async with stdio_client(params) as (read, write):
        async with ClientSession(read, write) as session:
            await session.initialize()
            tools_resp = await session.list_tools()
            tool_names = {t.name for t in tools_resp.tools}
            assert len(tool_names) >= 7
            assert "get_player_resources" in tool_names
            assert "search_game_knowledge" in tool_names

            call_resp = await session.call_tool("get_visible_enemies", {})
            payload = json.loads(call_resp.content[0].text)
            assert payload["fog_of_war_enforced"] is True
