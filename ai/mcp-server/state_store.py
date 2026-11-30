"""Safe, visibility-filtered session state store and audit logger for the RTS MCP server.

Security invariants enforced here:
- Player identity and match_session are bound server-side (never accepted from LLM tool arguments).
- Any forbidden keys (hidden enemy positions, opponent economy, secrets) are stripped on ingestion.
- Every tool call is recorded in JSONL format without secrets or hidden data.
"""

from __future__ import annotations

import json
import os
import time
from datetime import datetime, timezone
from pathlib import Path
from typing import Any

MCP_DIR = Path(__file__).resolve().parent
DEFAULT_STATE_FILE = MCP_DIR / ".active_session.json"
LOG_DIR = MCP_DIR / "logs"
TOOL_LOG_FILE = LOG_DIR / "tool_calls.jsonl"
SECURITY_LOG_FILE = LOG_DIR / "security_events.jsonl"

FORBIDDEN_KEYS = {
    "hidden_enemies",
    "hidden_enemy_positions",
    "hidden_resources",
    "opponent_economy",
    "opponent_resources",
    "opponent_army",
    "unexplored_map",
    "full_world_state",
    "api_key",
    "token",
    "auth_token",
    "password",
    "secret",
}

DEFAULT_SAFE_SNAPSHOT: dict[str, Any] = {
    "match_id": "class-demo-01",
    "match_session": "demo-session-01",
    "player_slot": 1,
    "resources": {
        "wood": 420,
        "food": 180,
        "gold": 250,
        "population": 10,
        "population_cap": 16,
    },
    "own_army": [
        {"type": "Worker", "count": 4},
        {"type": "Spearman", "count": 3},
        {"type": "Archer", "count": 5},
    ],
    "own_buildings": [
        {"type": "TownCenter", "count": 1},
        {"type": "Barracks", "count": 1},
        {"type": "House", "count": 1},
    ],
    "visible_enemies": [
        {"type": "Cavalry", "count": 4, "zone": "NorthGate"}
    ],
    "unlocked_tech": ["AgeII"],
    "recent_events": [
        {"type": "UNDER_ATTACK", "zone": "NorthGate", "seconds_ago": 8}
    ],
}


def _strip_forbidden(obj: Any) -> Any:
    """Recursively strip any forbidden/secret keys from incoming snapshots."""
    if isinstance(obj, dict):
        return {
            k: _strip_forbidden(v)
            for k, v in obj.items()
            if str(k).lower() not in FORBIDDEN_KEYS
        }
    if isinstance(obj, list):
        return [_strip_forbidden(item) for item in obj]
    return obj


def _redact_args(args: dict[str, Any] | None) -> dict[str, Any]:
    if not args:
        return {}
    redacted: dict[str, Any] = {}
    for k, v in args.items():
        if any(s in str(k).lower() for s in ("key", "token", "secret", "pass")):
            redacted[k] = "[REDACTED]"
        else:
            redacted[k] = v
    return redacted


class SessionStateStore:
    """File-backed safe snapshot store shared between AI Gateway and MCP server subprocess."""

    def __init__(self, state_file: Path | None = None) -> None:
        env_path = os.getenv("RTS_SESSION_STATE_FILE")
        self.state_file = state_file or (Path(env_path) if env_path else DEFAULT_STATE_FILE)

    def save_snapshot(self, snapshot: dict[str, Any]) -> dict[str, Any]:
        """Sanitize and persist a visibility-filtered snapshot from Unity."""
        clean = _strip_forbidden(snapshot)
        clean.setdefault("match_id", "local-match")
        clean.setdefault("match_session", f"session-{int(time.time())}")
        clean.setdefault("resources", {"wood": 0, "food": 0, "gold": 0, "population": 0, "population_cap": 10})
        clean.setdefault("own_army", [])
        clean.setdefault("own_buildings", [])
        clean.setdefault("visible_enemies", [])
        clean.setdefault("unlocked_tech", [])
        clean.setdefault("recent_events", [])
        clean["updated_at"] = datetime.now(timezone.utc).isoformat()

        self.state_file.parent.mkdir(parents=True, exist_ok=True)
        tmp_path = self.state_file.with_suffix(".tmp")
        tmp_path.write_text(json.dumps(clean, indent=2, ensure_ascii=False), encoding="utf-8")
        tmp_path.replace(self.state_file)
        return clean

    def load_snapshot(self) -> dict[str, Any]:
        """Load the current safe session snapshot (falls back to demo snapshot if unset)."""
        if not self.state_file.exists():
            return json.loads(json.dumps(DEFAULT_SAFE_SNAPSHOT))
        try:
            raw = json.loads(self.state_file.read_text(encoding="utf-8"))
            return _strip_forbidden(raw)
        except Exception:
            return json.loads(json.dumps(DEFAULT_SAFE_SNAPSHOT))


def log_tool_call(
    tool: str,
    match_session: str,
    duration_ms: float,
    status: str,
    result_count: int,
    arguments: dict[str, Any] | None = None,
    error: str | None = None,
) -> dict[str, Any]:
    """Append a structured tool-call audit record (Appendix A.3 format)."""
    LOG_DIR.mkdir(parents=True, exist_ok=True)
    record: dict[str, Any] = {
        "timestamp": datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "match_session": match_session,
        "tool": tool,
        "arguments": _redact_args(arguments),
        "duration_ms": round(duration_ms, 2),
        "status": status,
        "result_count": result_count,
    }
    if error:
        record["error"] = error
    with TOOL_LOG_FILE.open("a", encoding="utf-8") as f:
        f.write(json.dumps(record, ensure_ascii=False) + "\n")
    return record


def log_security_event(
    match_session: str,
    event_type: str,
    detail: str,
    prompt_excerpt: str = "",
) -> dict[str, Any]:
    """Append a security/prompt-injection audit record."""
    LOG_DIR.mkdir(parents=True, exist_ok=True)
    record = {
        "timestamp": datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "match_session": match_session,
        "event_type": event_type,
        "detail": detail,
        "prompt_excerpt": prompt_excerpt[:240],
    }
    with SECURITY_LOG_FILE.open("a", encoding="utf-8") as f:
        f.write(json.dumps(record, ensure_ascii=False) + "\n")
    return record
