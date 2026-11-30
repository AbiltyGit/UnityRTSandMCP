"""Reproducible local RAG indexer and hybrid retriever for CSE-377 RTS knowledge base.

Builds a deterministic TF-IDF + token-overlap vector index from:
  - ai/rag/knowledge/units.json
  - ai/rag/knowledge/technologies.json
  - ai/rag/knowledge/rules.md

Artifacts are written to ai/rag/index/ so retrieval is fast (<5ms),
offline-reproducible, and returns traceable source_id chunks.
"""

from __future__ import annotations

import json
import math
import re
from dataclasses import dataclass
from pathlib import Path
from typing import Any

import numpy as np

RAG_DIR = Path(__file__).resolve().parent
KNOWLEDGE_DIR = RAG_DIR / "knowledge"
INDEX_DIR = RAG_DIR / "index"

STOPWORDS = {
    "a", "an", "the", "is", "are", "was", "were", "be", "been", "to", "of",
    "and", "or", "in", "on", "at", "for", "with", "by", "as", "it", "this",
    "that", "from", "into", "if", "when", "can", "i", "my", "me", "do", "does",
    "what", "how", "should", "now", "your", "you", "they", "them", "their",
}


def tokenize(text: str) -> list[str]:
    """Normalize text into lowercase alphanumeric tokens with simple stemming."""
    raw = re.findall(r"[a-z0-9_]+", text.lower())
    tokens: list[str] = []
    for tok in raw:
        if len(tok) <= 1 or tok in STOPWORDS:
            continue
        # Simple plural normalization so 'spearmen'/'spearman', 'archers'/'archer' match cleanly
        if tok == "spearmen":
            tok = "spearman"
        elif tok == "cavalries":
            tok = "cavalry"
        elif tok.endswith("ies") and len(tok) > 4:
            tok = tok[:-3] + "y"
        elif tok.endswith("s") and not tok.endswith("ss") and len(tok) > 3:
            tok = tok[:-1]
        tokens.append(tok)
    return tokens


@dataclass
class RetrievalResult:
    id: str
    kind: str
    title: str
    score: float
    text: str
    metadata: dict[str, Any]


def load_knowledge_chunks(knowledge_dir: Path = KNOWLEDGE_DIR) -> list[dict[str, Any]]:
    """Load and normalize unit, technology, and rule records into indexable chunks."""
    chunks: list[dict[str, Any]] = []

    units_path = knowledge_dir / "units.json"
    if units_path.exists():
        for u in json.loads(units_path.read_text(encoding="utf-8")):
            cost_str = ", ".join(f"{k}={v}" for k, v in u.get("cost", {}).items() if v > 0) or "free"
            text = (
                f"Unit: {u['name']}. Trained at: {u['trained_at']}. "
                f"Cost: {cost_str}. Population: {u.get('population_cost', 1)}. "
                f"Stats: HP={u['health']}, Damage={u['damage']}, Armor={u['armor']}, "
                f"Speed={u['speed']}, Range={u['range']}. "
                f"Requires tech: {', '.join(u.get('requires_tech', [])) or 'None'}. "
                f"Strengths/Counters: {', '.join(u.get('strengths', []))}. "
                f"Weaknesses: {', '.join(u.get('weaknesses', []))}. "
                f"{u['description']}"
            )
            chunks.append({
                "id": u["id"],
                "kind": "unit",
                "title": u["name"],
                "text": text,
                "metadata": u,
            })

    tech_path = knowledge_dir / "technologies.json"
    if tech_path.exists():
        for t in json.loads(tech_path.read_text(encoding="utf-8")):
            cost_str = ", ".join(f"{k}={v}" for k, v in t.get("cost", {}).items() if v > 0) or "free"
            prereq = ", ".join(t.get("prerequisite", [])) or "None"
            text = (
                f"Technology: {t['name']} ({t.get('display_name', t['name'])}). "
                f"Building: {t['required_building']}. Prerequisite: {prereq}. "
                f"Cost: {cost_str}. Effect: {t['effect']} "
                f"Unlock condition: {t['unlock_condition']} {t['description']}"
            )
            chunks.append({
                "id": t["id"],
                "kind": "technology",
                "title": t["name"],
                "text": text,
                "metadata": t,
            })

    rules_path = knowledge_dir / "rules.md"
    if rules_path.exists():
        raw_md = rules_path.read_text(encoding="utf-8")
        sections = re.split(r"^##\s+", raw_md, flags=re.MULTILINE)
        for sec in sections[1:]:
            lines = sec.strip().splitlines()
            if not lines:
                continue
            header = lines[0].strip()
            body = "\n".join(lines[1:]).strip()
            if ":" in header:
                sec_id, title = [part.strip() for part in header.split(":", 1)]
            else:
                sec_id = re.sub(r"[^a-z0-9_]+", "_", header.lower()).strip("_")
                title = header
            chunks.append({
                "id": sec_id,
                "kind": "rule",
                "title": title,
                "text": f"Rule ({title}): {body}",
                "metadata": {"section": title},
            })

    return chunks


def build_index(
    knowledge_dir: Path = KNOWLEDGE_DIR,
    index_dir: Path = INDEX_DIR,
) -> dict[str, Any]:
    """Build and persist the TF-IDF vector index to disk."""
    index_dir.mkdir(parents=True, exist_ok=True)
    chunks = load_knowledge_chunks(knowledge_dir)
    if not chunks:
        raise ValueError(f"No knowledge chunks found in {knowledge_dir}")

    tokenized_docs = [tokenize(f"{c['title']} {c['text']}") for c in chunks]
    vocab: dict[str, int] = {}
    df: dict[str, int] = {}

    for doc in tokenized_docs:
        for tok in set(doc):
            df[tok] = df.get(tok, 0) + 1
            if tok not in vocab:
                vocab[tok] = len(vocab)

    n_docs = len(chunks)
    n_terms = len(vocab)
    idf = np.zeros(n_terms, dtype=np.float32)
    for term, idx in vocab.items():
        idf[idx] = math.log((n_docs + 1) / (df[term] + 1)) + 1.0

    matrix = np.zeros((n_docs, n_terms), dtype=np.float32)
    for doc_idx, doc in enumerate(tokenized_docs):
        if not doc:
            continue
        tf: dict[str, int] = {}
        for tok in doc:
            tf[tok] = tf.get(tok, 0) + 1
        for tok, count in tf.items():
            term_idx = vocab[tok]
            matrix[doc_idx, term_idx] = (1.0 + math.log(count)) * idf[term_idx]
        norm = float(np.linalg.norm(matrix[doc_idx]))
        if norm > 0:
            matrix[doc_idx] /= norm

    meta_payload = {
        "version": 1,
        "num_chunks": n_docs,
        "vocab": vocab,
        "idf": idf.tolist(),
        "chunks": chunks,
    }
    (index_dir / "knowledge_index.json").write_text(
        json.dumps(meta_payload, indent=2, ensure_ascii=False), encoding="utf-8"
    )
    np.savez_compressed(index_dir / "tfidf_matrix.npz", matrix=matrix)
    return {"num_chunks": n_docs, "vocab_size": n_terms, "index_dir": str(index_dir)}


class KnowledgeIndex:
    """In-memory hybrid cosine + title-boost retriever backed by the persisted index."""

    def __init__(self, index_dir: Path = INDEX_DIR) -> None:
        self.index_dir = index_dir
        meta_path = index_dir / "knowledge_index.json"
        mat_path = index_dir / "tfidf_matrix.npz"
        if not meta_path.exists() or not mat_path.exists():
            build_index(KNOWLEDGE_DIR, index_dir)
        payload = json.loads(meta_path.read_text(encoding="utf-8"))
        self.vocab: dict[str, int] = payload["vocab"]
        self.idf = np.array(payload["idf"], dtype=np.float32)
        self.chunks: list[dict[str, Any]] = payload["chunks"]
        self.matrix: np.ndarray = np.load(mat_path)["matrix"]

    def search(self, query: str, top_k: int = 3) -> list[RetrievalResult]:
        top_k = max(1, min(int(top_k), 5))
        q_tokens = tokenize(query)
        if not q_tokens:
            return []

        q_vec = np.zeros(len(self.vocab), dtype=np.float32)
        tf: dict[str, int] = {}
        for tok in q_tokens:
            if tok in self.vocab:
                tf[tok] = tf.get(tok, 0) + 1
        for tok, count in tf.items():
            idx = self.vocab[tok]
            q_vec[idx] = (1.0 + math.log(count)) * self.idf[idx]

        q_norm = float(np.linalg.norm(q_vec))
        if q_norm > 0:
            q_vec /= q_norm
            cosine_scores = self.matrix @ q_vec
        else:
            cosine_scores = np.zeros(len(self.chunks), dtype=np.float32)

        q_set = set(q_tokens)
        scored: list[tuple[float, int]] = []
        for i, chunk in enumerate(self.chunks):
            title_tokens = set(tokenize(chunk["title"]))
            title_boost = 0.25 if (title_tokens & q_set) else 0.0
            score = float(cosine_scores[i]) + title_boost
            if score > 0.01:
                scored.append((score, i))

        scored.sort(key=lambda pair: pair[0], reverse=True)
        results: list[RetrievalResult] = []
        for score, idx in scored[:top_k]:
            c = self.chunks[idx]
            results.append(
                RetrievalResult(
                    id=c["id"],
                    kind=c["kind"],
                    title=c["title"],
                    score=round(score, 4),
                    text=c["text"],
                    metadata=c["metadata"],
                )
            )
        return results


if __name__ == "__main__":
    stats = build_index()
    print(f"Built RAG index: {stats}")
    idx = KnowledgeIndex()
    for sample_q in ["counter cavalry", "What does Iron Weapons do?", "population house cost"]:
        hits = idx.search(sample_q, top_k=3)
        print(f"\nQuery: {sample_q}")
        for h in hits:
            print(f"  - [{h.id}] (score={h.score}) {h.title}")
