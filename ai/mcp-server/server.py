"""Custom RTS MCP Server using the official Python MCP SDK.

Run locally with MCP Inspector:
    uv run --python .venv/bin/python mcp dev ai/mcp-server/server.py

Or run over stdio (used by the AI Agent Runner):
    .venv/bin/python ai/mcp-server/server.py
"""

from __future__ import annotations

import sys
from pathlib import Path
from typing import Any

MCP_ROOT = Path(__file__).resolve().parent
if str(MCP_ROOT) not in sys.path:
    sys.path.insert(0, str(MCP_ROOT))

from mcp.server import MCPServer  # noqa: E402
from tools.rts_tools import RTSToolKit  # noqa: E402

mcp = MCPServer("RTS Strategic Commander")
toolkit = RTSToolKit()


@mcp.tool()
def get_player_resources() -> dict[str, Any]:
    """Return current wood, food, gold, and population capacity for the authenticated player."""
    return toolkit.get_player_resources()


@mcp.tool()
def get_army_status() -> dict[str, Any]:
    """Return the authenticated player's owned military/worker units and buildings."""
    return toolkit.get_army_status()


@mcp.tool()
def get_visible_enemies() -> dict[str, Any]:
    """Return ONLY enemy units currently visible under fog-of-war. Never reveals hidden state."""
    return toolkit.get_visible_enemies()


@mcp.tool()
def get_technology_status() -> dict[str, Any]:
    """Return unlocked technologies and currently researchable upgrades for the player."""
    return toolkit.get_technology_status()


@mcp.tool()
def estimate_plan_cost(items: list[dict[str, Any]]) -> dict[str, Any]:
    """Calculate total resource/population cost and affordability for proposed units, buildings, or technologies.

    Each item must be a dict: {"kind": "unit"|"building"|"technology", "id": "<name>", "count": <int 1..20>}.
    """
    return toolkit.estimate_plan_cost(items)


@mcp.tool()
def search_game_knowledge(query: str, top_k: int = 3) -> dict[str, Any]:
    """Retrieve relevant unit, technology, counter, and game-rule chunks with source_ids from the RAG knowledge base."""
    return toolkit.search_game_knowledge(query=query, top_k=top_k)


@mcp.tool()
def get_recent_events(seconds: int = 30) -> dict[str, Any]:
    """Return safe recent gameplay events (attacks, completions, losses) within the last N seconds (1..300)."""
    return toolkit.get_recent_events(seconds=seconds)


@mcp.tool()
def get_legal_actions() -> dict[str, Any]:
    """Return the deterministic Legal Action Mask across factorized heads (production, workers, army)."""
    return toolkit.get_legal_actions()


if __name__ == "__main__":
    mcp.run()
