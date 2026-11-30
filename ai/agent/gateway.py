"""FastAPI AI Gateway bridging Unity 6 RTS Client/Host and the MCP/LLM Agent Runner.

Run locally:
    .venv/bin/uvicorn ai.agent.gateway:app --host 127.0.0.1 --port 8000
"""

from __future__ import annotations

import json
import os
import sys
from datetime import datetime, timezone
from pathlib import Path
from typing import Any

from dotenv import load_dotenv
from fastapi import FastAPI, HTTPException
from fastapi.middleware.cors import CORSMiddleware
from pydantic import BaseModel, Field

AGENT_DIR = Path(__file__).resolve().parent
AI_ROOT = AGENT_DIR.parent
PROJECT_ROOT = AI_ROOT.parent
MCP_SERVER_DIR = AI_ROOT / "mcp-server"
LAYA_DIR = AI_ROOT / "laya"

load_dotenv(PROJECT_ROOT / ".env")

for p in (AGENT_DIR, MCP_SERVER_DIR, LAYA_DIR):
    if str(p) not in sys.path:
        sys.path.insert(0, str(p))

from agent_runner import RTSAgentRunner, validate_action_plan  # noqa: E402
from laya_student import LayaStudent  # noqa: E402
from llm_adapters import create_llm_adapter  # noqa: E402
from state_store import LOG_DIR, SessionStateStore  # noqa: E402

DECISION_LOG_FILE = LOG_DIR / "hitl_decisions.jsonl"

app = FastAPI(title="CSE-377 RTS AI Gateway", version="1.1.0")
app.add_middleware(
    CORSMiddleware,
    allow_origins=["*"],
    allow_methods=["*"],
    allow_headers=["*"],
)

store = SessionStateStore()
laya_student = LayaStudent()


class AskRequest(BaseModel):
    question: str = Field(..., min_length=1, max_length=600)
    snapshot: dict[str, Any] | None = None
    provider: str | None = None


class DecisionLogRequest(BaseModel):
    match_session: str = "local-session"
    decision: str = Field(..., pattern="^(APPROVE|REJECT|VALIDATION_REJECTED)$")
    summary: str = ""
    actions_count: int = 0
    reason: str = ""


class ValidatePlanRequest(BaseModel):
    plan: dict[str, Any]


@app.get("/health")
async def health() -> dict[str, Any]:
    provider = os.getenv("LLM_PROVIDER", "gemini")
    model = (
        os.getenv("GEMINI_MODEL", "gemini-3.5-flash-lite")
        if provider == "gemini"
        else os.getenv("OLLAMA_MODEL", "qwen2.5:3b")
    )
    return {
        "status": "ok",
        "provider": provider,
        "model": model,
    }


class LayaRequest(BaseModel):
    snapshot: dict[str, Any] | None = None


@app.post("/api/laya-recommend")
async def laya_instant_recommend(req: LayaRequest) -> dict[str, Any]:
    """Layer 1+2 instant (<10ms) recommendation via Legal Action Mask + Laya 3-head kNN."""
    snap = store.save_snapshot(req.snapshot) if req.snapshot is not None else store.load_snapshot()
    return laya_student.recommend(snap)


@app.post("/api/ask")
async def ask_commander(req: AskRequest) -> dict[str, Any]:
    snap = store.save_snapshot(req.snapshot) if req.snapshot is not None else store.load_snapshot()
    laya_out = laya_student.recommend(snap)
    try:
        adapter = create_llm_adapter(req.provider)
        runner = RTSAgentRunner(adapter=adapter)
        res = await runner.ask(req.question)
        res["laya_instant"] = laya_out
        return res
    except Exception as exc:
        raise HTTPException(status_code=500, detail=f"AI Gateway error: {exc}") from exc


@app.post("/api/log-decision")
async def log_hitl_decision(req: DecisionLogRequest) -> dict[str, Any]:
    LOG_DIR.mkdir(parents=True, exist_ok=True)
    record = {
        "timestamp": datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
        "match_session": req.match_session,
        "decision": req.decision,
        "summary": req.summary[:200],
        "actions_count": req.actions_count,
        "reason": req.reason[:250],
    }
    with DECISION_LOG_FILE.open("a", encoding="utf-8") as f:
        f.write(json.dumps(record, ensure_ascii=False) + "\n")
    return {"status": "logged", "record": record}


@app.post("/api/validate-plan")
async def validate_plan_endpoint(req: ValidatePlanRequest) -> dict[str, Any]:
    is_valid, errors = validate_action_plan(req.plan)
    return {"valid": is_valid, "errors": errors}
