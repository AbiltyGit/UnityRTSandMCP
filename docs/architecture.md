# System Architecture — CSE377-RTS

## 1. End-to-End Logical Data Flow

```text
PLAYER
  |
  v
Unity 6 RTS Client / Host (Photon PUN 2 — Master Client Authoritative)
  |  (VisibilityService -> AiSafeSnapshot [fog-of-war filtered] + question)
  v
FastAPI AI Gateway (ai/agent/gateway.py)
  |  (SessionStateStore strips forbidden keys, binds match_session server-side)
  v
RTSAgentRunner (ai/agent/agent_runner.py)
  |  <--> LLMProviderAdapter (GeminiAdapter primary | OllamaAdapter local fallback)
  |  <--> MCP Client (stdio)
  |         |
  |         v
  |       Custom RTS MCP Server (ai/mcp-server/server.py)
  |         +--> get_player_resources
  |         +--> get_army_status
  |         +--> get_visible_enemies        (fog-of-war filtered only)
  |         +--> get_technology_status
  |         +--> estimate_plan_cost         (deterministic cost/pop check)
  |         +--> search_game_knowledge      (local TF-IDF RAG -> source_ids)
  |         +--> get_recent_events
  v
Validated ActionPlan JSON (Draft 2020-12 Schema)
  |
  v
Unity AiCommanderPanel (Human-in-the-Loop: APPROVE PLAN / REJECT / ASK WHY)
  |
  v
Unity GameActionValidator (re-checks live resources, buildings, pop cap, whitelists)
  |
  v
Photon PUN 2 Master Client Authoritative Execution (RPC -> state sync)
```

## 2. Multiplayer Trade-off: Photon PUN 2 vs. Photon Fusion 2.x

We selected **Photon PUN 2** for rapid classroom prototyping while enforcing an explicit **Master Client Authority** model:
- All gameplay-impacting commands (unit training, building construction, combat damage, tech research, win/lose triggers, and AI-approved plans) are routed via RPCs to the Master Client, which validates resources, ownership, and population cap before executing and synchronizing via `PhotonView` / `PhotonNetwork.Instantiate` / Room Custom Properties.
- **Trade-off vs. Photon Fusion 2.x:** PUN 2 is room/RPC/PhotonView-based (maintenance/LTS) and lacks Fusion's built-in tick-accurate state replication, client-side prediction, lag compensation, and strict server/host `NetworkBehaviour` state authority. For a production competitive RTS with hundreds of units, Fusion 2.x Host/Dedicated Server mode provides stronger anti-cheat guarantees and lower bandwidth overhead via delta-compressed snapshots.

## 3. Provider-Neutral LLM Adapter Pattern

`ai/agent/llm_adapters.py` defines an abstract `LLMProviderAdapter` interface:
- **`GeminiAdapter`** (default): Uses the official `google-genai` SDK (`gemini-3.5-flash-lite` with automatic fallback chain) for low-latency cloud tool-calling and structured output.
- **`OllamaAdapter`** (optional fallback): Connects to a local Ollama server (`/api/chat`) so the system remains decoupled from any single cloud vendor and can run offline on capable GPUs.
