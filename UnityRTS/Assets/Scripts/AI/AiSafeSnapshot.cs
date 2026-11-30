using System;

namespace CSE377.RTS.AI
{
    [Serializable]
    public class AiResourceSnapshot
    {
        public int wood;
        public int food;
        public int gold;
        public int population;
        public int population_cap;
    }

    [Serializable]
    public class UnitSummary
    {
        public string type;
        public int count;
    }

    [Serializable]
    public class BuildingSummary
    {
        public string type;
        public int count;
    }

    [Serializable]
    public class VisibleEnemySummary
    {
        public string type;
        public int count;
        public string zone;
    }

    [Serializable]
    public class RecentEventSummary
    {
        public string type;
        public string zone;
        public int seconds_ago;
    }

    /// <summary>
    /// Fog-of-war filtered snapshot sent from Unity to the AI Gateway.
    /// IMPORTANT: Never include hidden enemy positions, hidden resources,
    /// opponent economy, or any server-only secret state.
    /// </summary>
    [Serializable]
    public class AiSafeSnapshot
    {
        public string match_id;
        public string match_session;
        public int player_slot;
        public AiResourceSnapshot resources;
        public UnitSummary[] own_army;
        public BuildingSummary[] own_buildings;
        public VisibleEnemySummary[] visible_enemies;
        public string[] unlocked_tech;
        public RecentEventSummary[] recent_events;
    }

    [Serializable]
    public class AiAskRequest
    {
        public string question;
        public AiSafeSnapshot snapshot;
        public string provider;
    }

    [Serializable]
    public class AiAction
    {
        public string action_type;
        public string unit_type;
        public string building_type;
        public string tech_name;
        public int count;
        public string target_zone;
        public string reason;
    }

    [Serializable]
    public class RTSActionPlan
    {
        public string summary;
        public float confidence;
        public AiAction[] actions;
    }

    [Serializable]
    public class ToolCallTrace
    {
        public int step;
        public string tool;
        public float duration_ms;
        public string status;
    }

    [Serializable]
    public class RagSourceInfo
    {
        public string source_id;
        public string title;
        public float score;
    }

    [Serializable]
    public class AiGatewayResponse
    {
        public RTSActionPlan action_plan;
        public bool schema_valid;
        public string[] schema_errors;
        public ToolCallTrace[] tool_calls;
        public RagSourceInfo[] rag_sources;
        public bool security_flagged;
        public float latency_ms;
        public string provider;
        public string model;
    }

    [Serializable]
    public class HitlDecisionLogRequest
    {
        public string match_session;
        public string decision;
        public string summary;
        public int actions_count;
        public string reason;
    }

    [Serializable]
    public class LayaHeadDecision
    {
        public string action;
        public string reason;
    }

    [Serializable]
    public class LayaFactorizedDecision
    {
        public LayaHeadDecision production;
        public LayaHeadDecision workers;
        public LayaHeadDecision army;
    }

    [Serializable]
    public class LayaRequest
    {
        public AiSafeSnapshot snapshot;
    }

    [Serializable]
    public class LayaResponse
    {
        public string layer;
        public float latency_ms;
        public int memory_size;
        public int k_neighbors;
        public LayaFactorizedDecision decision;
        public RTSActionPlan action_plan;
    }
}
