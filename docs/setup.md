# Setup & Run Instructions (CSE377-RTS)

## 1. Prerequisites
- **Unity 6** (with Windows Build Support - Mono)
- **Photon PUN 2** (imported via Unity Asset Store / Package Manager) + free Photon App ID
- **Python 3.12+** and **uv**
- **Gemini API Key** (or optional local **Ollama** server)

## 2. Environment Configuration
1. Copy `.env.example` to `.env` in the repository root:
   ```bash
   cp .env.example .env
   ```
2. Set `GEMINI_API_KEY` in `.env` (or switch to `LLM_PROVIDER=ollama` with a local Ollama model).
3. Never commit `.env` or `PhotonServerSettings.asset` containing real credentials.

## 3. Python AI Environment (MCP + RAG + Gateway)
```bash
uv venv .venv --python 3.12
uv pip install --python .venv/bin/python -r ai/requirements.txt
.venv/bin/python ai/rag/build_index.py
```

## 4. Running & Testing the AI Components
- **Run MCP unit & stdio protocol tests:**
  ```bash
  .venv/bin/pytest ai/mcp-server/tests/test_mcp_tools.py -v
  ```
- **Inspect MCP server with MCP Inspector:**
  ```bash
  uv run --python .venv/bin/python mcp dev ai/mcp-server/server.py
  ```
- **Start the AI Gateway for Unity (default `http://127.0.0.1:8000`):**
  ```bash
  .venv/bin/uvicorn ai.agent.gateway:app --host 127.0.0.1 --port 8000
  ```
- **Run the repeatable 14-prompt Evaluation Suite:**
  ```bash
  .venv/bin/python evaluation/run_eval.py
  ```

## 5. Unity 6 Setup
1. Open `UnityRTS/` in Unity 6.
2. In **Window → Photon Unity Networking → PUN Wizard**, paste your Photon PUN App ID and save (`Ctrl+S`).
3. Use **Tools → CSE377 RTS → Build Complete RTS Scene** to auto-generate the playable multiplayer RTS scene, prefabs, Fog-of-War, HUD, and AI Strategic Commander Approval Panel.
