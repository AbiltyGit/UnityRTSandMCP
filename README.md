# CSE-377 Game Programming — Agentic Multiplayer RTS Project

Unity 6 + Photon (Fusion 2.x / PUN 2) + Custom MCP Server + LLM Agent + RAG + Human-in-the-Loop + Fog-of-War Security.

## Project Structure

- `UnityRTS/` — Unity 6 3D RTS project (C#, Photon networking, AI approval UI & validator)
- `ai/mcp-server/` — Custom Python MCP server exposing safe, visibility-filtered game tools
- `ai/agent/` — LLM agent runner, AI gateway, and `ActionPlan` JSON schema
- `ai/rag/` — Static game knowledge base (`units.json`, `technologies.json`, `rules.md`) and local retrieval index
- `evaluation/` — Repeatable evaluation prompts, raw logs/results, and prompt-injection security tests
- `docs/` — Architecture notes, setup guide, and IEEE-style final technical report
