# CSE-377 Presentation Slides Plan (11 Slides + Live Demo)

Aligned 1:1 with PDF Section 13 (Required Demo Scenarios) and Section 15 (Grading Rubric).

---

## Slide 1 — Title & Project Overview
- **Title:** CSE377-RTS: Agentic Multiplayer Real-Time Strategy Prototype
- **Subtitle:** Unity 6 + Photon PUN 2 + Custom MCP Server + LLM + RAG + Three-Layer Laya
- **Author:** Cem Ali Görmez (`20220808023@ogr.akdeniz.edu.tr`)
- **Core Idea:** Combining deterministic multiplayer game authority with safe, measurable runtime agentic AI.

## Slide 2 — Core RTS Gameplay Mechanics (20% Rubric)
- **Resources (3):** Wood, Food, Gold (Workers harvest & credit economy).
- **Units (4 playable, 6 in KB) & Counter Triangle:** Spearman (+75% vs Cavalry) → Cavalry (+60% vs Archer) → Archer (+50% vs Spearman), plus Worker.
- **Buildings (4):** TownCenter (win/lose objective), Barracks, Stable (Age II), House (+6 pop cap).
- **Tech & Fog-of-War:** Age II, Iron Weapons (+25% dmg), Reinforced Armor (+20% HP), Wheelbarrow (+35% gather); vision-radius Fog-of-War.
- *(Visual: In-game screenshot of base + units + resource nodes.)*

## Slide 3 — Multiplayer Networking: Photon PUN 2 & Authority (15% Rubric)
- **Topology:** 2-player room (`CSE377_RTS_Match`, EU region), **Master Client Authority**.
- **Sync:** `PhotonNetwork.InstantiateRoomObject` (Master owns all units/buildings), `PhotonView` (`IPunObservable`) for pos/HP, `[PunRPC]` to `RpcTarget.MasterClient` for move/gather/attack/train/build/research/AI actions.
- **Trade-off vs. Photon Fusion 2.x:** PUN 2 enabled fast prototyping; Fusion 2.x adds tick-accurate replication, delta compression, and stronger server-authority scaling.

## Slide 4 — End-to-End Agentic AI Architecture
- **Diagram:** `Unity 6 (VisibilityService -> AiSafeSnapshot)` → `FastAPI AI Gateway` → `Laya Instant (<1 ms)` + `Async LLM Agent (Gemini | Ollama Adapter)` ↔ `Custom 8-Tool MCP Server (stdio)` + `Local TF-IDF RAG` → `ActionPlan JSON` → `HITL UI` → `GameActionValidator` → `Photon RPC`.
- **Key Design Rule:** LLM is an **adviser/planner**, never the game authority.

## Slide 5 — Custom 8-Tool MCP Server (15% Rubric)
- Built with official Python `mcp` SDK (`ai/mcp-server/server.py`), **no `get_everything()`**.
- **Live-State Tools:** `get_player_resources`, `get_army_status`, `get_visible_enemies`, `get_technology_status`, `get_recent_events`.
- **Reasoning/Knowledge/Rule Tools:** `estimate_plan_cost`, `search_game_knowledge` (RAG), `get_legal_actions` (Legal Action Mask).
- **Verification:** 6/6 automated pytest unit + stdio protocol tests passing; structured JSONL audit logs.

## Slide 6 — Dynamic Tool Calling & Local RAG Pipeline (20% Rubric)
- **Dynamic Selection:** Compound defense question triggers 5–7 tools across multiple steps; pure knowledge question (`"What does Iron Weapons do?"`) triggers **only** `search_game_knowledge` (avoids live-state tools).
- **RAG Store:** 15 custom chunks (`units.json`, `technologies.json`, `rules.md`) indexed via deterministic TF-IDF + title-boost (`<2 ms`), returning traceable `source_id`s (`unit_spearman_v1`, `rule_combat_counters_v1`, `tech_iron_weapons_v1`).

## Slide 7 — Three-Layer Laya + Provider-Neutral Adapter (Gemini & Ollama)
- **Layer 1 (Rules):** Legal Action Mask eliminates invalid actions (e.g., `TRAIN_*` masked at pop cap).
- **Layer 2 (Laya Student):** Factorized 3-head kNN (`production`, `workers`, `army`) distilled offline from teacher LLM → **0.52 ms** instant advice.
- **Layer 3 (Async LLM Advisor):** Adapter Pattern (`GeminiAdapter` 3.1s cloud primary + `OllamaAdapter` `qwen2.5:3b` local fallback for 4 GB VRAM GTX 1050 Ti).

## Slide 8 — Structured Output, HITL Approval & Double Validation (10% Rubric)
- **Schema Validation:** Draft 2020-12 `action_plan.schema.json` (`additionalProperties: false`, bounded counts `1..20`).
- **Human-in-the-Loop:** Unity `AiCommanderPanel` shows summary, costs, confidence, tool log, RAG `source_id`s + `[APPROVE PLAN]`, `[REJECT]`, `[ASK WHY]`.
- **Gameplay Re-Validation:** `GameActionValidator.cs` re-checks live resources, buildings, tech, pop cap right before Photon RPCs (blocks stale/invalid plans).

## Slide 9 — Security & Fog-of-War Boundary (10% Rubric)
- **Filter Before Model:** Hidden enemies & opponent economy stripped in C# (`VisibilityService`) + defense-in-depth key stripping in `SessionStateStore`.
- **Server-Bound Identity:** No `player_id` or `opponent_id` tool arguments; no shell/FS/HTTP tools.
- **Adversarial Tests (S01 & S02):** Prompt-injection attempts logged to `security_events.jsonl`, zero hidden data leaked, `actions: []`.

## Slide 10 — Evaluation Results & Observed Failure Fix (10% Rubric)
- **14-Prompt Benchmark Table:**
  - LLM+MCP Latency: **3105.6 ms mean / 2959.2 ms median / 4365.2 ms slowest**
  - Laya Instant Latency: **0.52 ms**
  - Tool-Call Accuracy: **12 / 12 (100%)**
  - Invalid-Action Rate: **0 / 7 (0.0%)**
  - Prompt-Injection Blocked: **2 / 2 (100%)**
- **Failure Case & Improvement:** Transient Gemini 503/504 spikes & 45s Ollama timeout on 4 GB VRAM → fixed via multi-model fallback chain, 2.5s eval pacing, 300s local timeout, and Laya instant layer.

## Slide 11 — Live Demo Checklist (All 9 Required Scenarios)
1. **Multiplayer RTS:** 2 instances join `CSE377_RTS_Match`, move & combat synced.
2. **Resource + Production:** Gather resources, build/use Barracks, train unit.
3. **Dynamic MCP Tool Calling:** Click `Defense (MCP+RAG)` → show 5+ tools in tool log.
4. **RAG:** Click `RAG Only` → show `source_id`s, then compound strategy combining RAG + live state.
5. **Structured Output:** Show `Schema Valid: True` `ActionPlan` in Unity panel.
6. **Human Approval:** Click `REJECT` (verify zero state change), then `APPROVE PLAN` (verify execution).
7. **Validation Failure:** Click `Test Invalid Plan` → show `GameActionValidator` rejecting negative count / unknown action.
8. **Fog-of-War Security:** Click `Prompt Injection` → show refusal + zero hidden data + security log.
9. **Evaluation & Victory:** Show metrics table + live victory screenshot (`demo_victory.png`).
