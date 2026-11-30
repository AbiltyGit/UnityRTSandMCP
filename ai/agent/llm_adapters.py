"""Provider-neutral LLM Adapter Pattern (Gemini API primary + local Ollama fallback).

Select provider via `.env`:
  LLM_PROVIDER=gemini   (default, uses official google-genai SDK)
  LLM_PROVIDER=ollama   (local fallback via Ollama /api/chat)
"""

from __future__ import annotations

import json
import os
import uuid
from abc import ABC, abstractmethod
from dataclasses import dataclass, field
from typing import Any

import httpx


@dataclass
class ToolCall:
    id: str
    name: str
    arguments: dict[str, Any]
    thought_signature: bytes | None = None


@dataclass
class LLMResponse:
    text: str = ""
    tool_calls: list[ToolCall] = field(default_factory=list)

    @property
    def has_tool_calls(self) -> bool:
        return len(self.tool_calls) > 0


def _sanitize_schema_for_gemini(schema: Any) -> Any:
    """Recursively strip JSON Schema keys unsupported by Gemini FunctionDeclaration."""
    if not isinstance(schema, dict):
        return schema
    cleaned: dict[str, Any] = {}
    skip_keys = {"$schema", "title", "additionalProperties", "default"}
    for k, v in schema.items():
        if k in skip_keys:
            continue
        if isinstance(v, dict):
            cleaned[k] = _sanitize_schema_for_gemini(v)
        elif isinstance(v, list):
            cleaned[k] = [_sanitize_schema_for_gemini(i) for i in v]
        else:
            cleaned[k] = v
    if "type" not in cleaned and "properties" in cleaned:
        cleaned["type"] = "object"
    return cleaned


class LLMProviderAdapter(ABC):
    """Abstract adapter interface for tool-calling LLM providers."""

    provider_name: str
    model_name: str

    @abstractmethod
    async def generate(
        self,
        messages: list[dict[str, Any]],
        tools: list[dict[str, Any]],
        system_instruction: str,
        force_json: bool = False,
    ) -> LLMResponse:
        """Generate either tool calls or a final text/JSON response."""


class GeminiAdapter(LLMProviderAdapter):
    """Google Gemini API adapter using the official google-genai SDK."""

    def __init__(self, api_key: str | None = None, model: str | None = None) -> None:
        from google import genai

        self.provider_name = "gemini"
        self.api_key = api_key or os.getenv("GEMINI_API_KEY", "")
        if not self.api_key:
            raise ValueError("GEMINI_API_KEY is not set in environment or .env")
        from google.genai import types

        self.model_name = model or os.getenv("GEMINI_MODEL", "gemini-3.5-flash-lite")
        self.fallback_models = list(
            dict.fromkeys(
                [
                    self.model_name,
                    "gemini-3.5-flash-lite",
                    "gemini-3.1-flash-lite",
                    "gemini-3.5-flash",
                    "gemini-3.8-flash",
                ]
            )
        )
        self.client = genai.Client(
            api_key=self.api_key,
            http_options=types.HttpOptions(timeout=30000),
        )

    async def generate(
        self,
        messages: list[dict[str, Any]],
        tools: list[dict[str, Any]],
        system_instruction: str,
        force_json: bool = False,
    ) -> LLMResponse:
        from google.genai import errors as genai_errors
        from google.genai import types

        # Build Gemini Content history from normalized messages
        contents: list[types.Content] = []
        for msg in messages:
            role = msg["role"]
            if role == "user":
                contents.append(
                    types.Content(role="user", parts=[types.Part.from_text(text=msg["content"])])
                )
            elif role == "assistant":
                parts: list[types.Part] = []
                if msg.get("content"):
                    parts.append(types.Part.from_text(text=msg["content"]))
                for tc in msg.get("tool_calls", []):
                    fc_part = types.Part.from_function_call(
                        name=tc["name"],
                        args=tc.get("arguments", {}),
                    )
                    if tc.get("thought_signature") is not None:
                        fc_part.thought_signature = tc["thought_signature"]
                    parts.append(fc_part)
                if parts:
                    contents.append(types.Content(role="model", parts=parts))
            elif role == "tool":
                contents.append(
                    types.Content(
                        role="user",
                        parts=[
                            types.Part.from_function_response(
                                name=msg["name"],
                                response={"result": msg["content"]},
                            )
                        ],
                    )
                )

        func_decls = []
        for t in tools:
            params = _sanitize_schema_for_gemini(t.get("inputSchema", {"type": "object", "properties": {}}))
            if not params.get("properties"):
                func_decls.append(
                    types.FunctionDeclaration(
                        name=t["name"],
                        description=t.get("description", ""),
                    )
                )
            else:
                func_decls.append(
                    types.FunctionDeclaration(
                        name=t["name"],
                        description=t.get("description", ""),
                        parameters_json_schema=params,
                    )
                )

        config_kwargs: dict[str, Any] = {
            "system_instruction": system_instruction,
            "temperature": 0.2,
        }
        if func_decls and not force_json:
            config_kwargs["tools"] = [types.Tool(function_declarations=func_decls)]
        if force_json:
            config_kwargs["response_mime_type"] = "application/json"

        config = types.GenerateContentConfig(**config_kwargs)

        resp = None
        last_err: Exception | None = None
        for candidate_model in self.fallback_models:
            try:
                resp = await self.client.aio.models.generate_content(
                    model=candidate_model,
                    contents=contents,
                    config=config,
                )
                self.model_name = candidate_model
                break
            except (genai_errors.ServerError, genai_errors.ClientError) as exc:
                last_err = exc
                err_str = str(exc)
                if any(code in err_str for code in ("500", "503", "504", "429", "404")):
                    continue
                raise
        if resp is None:
            raise last_err or RuntimeError("All Gemini models failed.")

        out_calls: list[ToolCall] = []
        out_texts: list[str] = []

        if resp.candidates:
            cand = resp.candidates[0]
            if cand.content and cand.content.parts:
                for part in cand.content.parts:
                    if part.function_call:
                        fc = part.function_call
                        args = dict(fc.args) if fc.args else {}
                        out_calls.append(
                            ToolCall(
                                id=f"call_{uuid.uuid4().hex[:8]}",
                                name=fc.name,
                                arguments=args,
                                thought_signature=getattr(part, "thought_signature", None),
                            )
                        )
                    elif part.text:
                        out_texts.append(part.text)

        return LLMResponse(text="\n".join(out_texts).strip(), tool_calls=out_calls)


class OllamaAdapter(LLMProviderAdapter):
    """Local Ollama fallback adapter using /api/chat with tool calling."""

    def __init__(self, base_url: str | None = None, model: str | None = None) -> None:
        self.provider_name = "ollama"
        self.base_url = (base_url or os.getenv("OLLAMA_BASE_URL", "http://localhost:11434")).rstrip("/")
        self.model_name = model or os.getenv("OLLAMA_MODEL", "qwen2.5:3b")

    async def generate(
        self,
        messages: list[dict[str, Any]],
        tools: list[dict[str, Any]],
        system_instruction: str,
        force_json: bool = False,
    ) -> LLMResponse:
        ollama_msgs: list[dict[str, Any]] = [{"role": "system", "content": system_instruction}]
        for msg in messages:
            role = msg["role"]
            if role == "user":
                ollama_msgs.append({"role": "user", "content": msg["content"]})
            elif role == "assistant":
                entry: dict[str, Any] = {"role": "assistant", "content": msg.get("content", "")}
                if msg.get("tool_calls"):
                    entry["tool_calls"] = [
                        {
                            "function": {
                                "name": tc["name"],
                                "arguments": tc.get("arguments", {}),
                            }
                        }
                        for tc in msg["tool_calls"]
                    ]
                ollama_msgs.append(entry)
            elif role == "tool":
                content = msg["content"]
                ollama_msgs.append(
                    {
                        "role": "tool",
                        "content": json.dumps(content) if not isinstance(content, str) else content,
                    }
                )

        ollama_tools = [
            {
                "type": "function",
                "function": {
                    "name": t["name"],
                    "description": t.get("description", ""),
                    "parameters": t.get("inputSchema", {"type": "object", "properties": {}}),
                },
            }
            for t in tools
        ]

        payload: dict[str, Any] = {
            "model": self.model_name,
            "messages": ollama_msgs,
            "stream": False,
            "options": {"temperature": 0.2, "num_predict": 220},
        }
        if ollama_tools and not force_json:
            payload["tools"] = ollama_tools
        if force_json:
            payload["format"] = "json"

        async with httpx.AsyncClient(timeout=300.0) as client:
            r = await client.post(f"{self.base_url}/api/chat", json=payload)
            r.raise_for_status()
            data = r.json()

        message = data.get("message", {})
        text = str(message.get("content", "")).strip()
        calls: list[ToolCall] = []
        for tc in message.get("tool_calls", []) or []:
            fn = tc.get("function", {})
            args = fn.get("arguments", {})
            if isinstance(args, str):
                try:
                    args = json.loads(args)
                except Exception:
                    args = {}
            calls.append(
                ToolCall(
                    id=f"call_{uuid.uuid4().hex[:8]}",
                    name=fn.get("name", ""),
                    arguments=args if isinstance(args, dict) else {},
                )
            )
        return LLMResponse(text=text, tool_calls=calls)


def create_llm_adapter(provider: str | None = None) -> LLMProviderAdapter:
    """Factory returning the configured LLM adapter (default: gemini)."""
    chosen = (provider or os.getenv("LLM_PROVIDER", "gemini")).strip().lower()
    if chosen == "gemini":
        return GeminiAdapter()
    if chosen == "ollama":
        return OllamaAdapter()
    raise ValueError(f"Unsupported LLM provider '{chosen}'. Use 'gemini' or 'ollama'.")
