using System.Collections.Generic;
using CSE377.RTS.AI;
using CSE377.RTS.Buildings;
using CSE377.RTS.Core;
using CSE377.RTS.Units;
using UnityEngine;

namespace CSE377.RTS.Combat
{
    /// <summary>
    /// Enforces Fog-of-War both visually (hiding enemy meshes outside vision radius)
    /// and in data (building AiSafeSnapshot with ONLY visible enemy units).
    /// </summary>
    public class VisibilityService : MonoBehaviour
    {
        public static VisibilityService Instance { get; private set; }
        public float updateInterval = 0.25f;
        private float _timer;

        private void Awake()
        {
            Instance = this;
        }

        private void Update()
        {
            _timer += Time.deltaTime;
            if (_timer < updateInterval) return;
            _timer = 0f;
            RefreshFogVisuals();
        }

        public bool IsPointVisibleToPlayer(Vector3 point, int playerSlot)
        {
            var mgr = RTSGameManager.Instance;
            if (mgr == null) return false;

            foreach (var u in mgr.AllUnits)
            {
                if (u != null && u.ownerSlot == playerSlot)
                {
                    if (Vector3.Distance(u.transform.position, point) <= u.visionRadius)
                        return true;
                }
            }

            foreach (var b in mgr.AllBuildings)
            {
                if (b != null && b.ownerSlot == playerSlot)
                {
                    if (Vector3.Distance(b.transform.position, point) <= b.visionRadius)
                        return true;
                }
            }
            return false;
        }

        public void RefreshFogVisuals()
        {
            var mgr = RTSGameManager.Instance;
            if (mgr == null) return;
            int localSlot = mgr.LocalPlayerSlot;

            foreach (var u in mgr.AllUnits)
            {
                if (u == null) continue;
                bool visible = u.ownerSlot == localSlot || IsPointVisibleToPlayer(u.transform.position, localSlot);
                u.SetFogVisible(visible);
            }

            foreach (var b in mgr.AllBuildings)
            {
                if (b == null) continue;
                bool visible = b.ownerSlot == localSlot || IsPointVisibleToPlayer(b.transform.position, localSlot);
                b.SetFogVisible(visible);
            }
        }

        /// <summary>
        /// Builds the visibility-filtered AiSafeSnapshot for the authenticated local player.
        /// Hidden enemies and opponent economy are strictly excluded BEFORE reaching the AI Gateway.
        /// </summary>
        public AiSafeSnapshot BuildSafeSnapshot(int playerSlot)
        {
            var mgr = RTSGameManager.Instance;
            var eco = mgr.GetEconomy(playerSlot);

            // Count own army
            var ownArmyCounts = new Dictionary<string, int>();
            foreach (var u in mgr.AllUnits)
            {
                if (u == null || u.ownerSlot != playerSlot) continue;
                string key = u.unitType.ToString();
                ownArmyCounts[key] = ownArmyCounts.TryGetValue(key, out int c) ? c + 1 : 1;
            }
            var ownArmyList = new List<UnitSummary>();
            foreach (var kv in ownArmyCounts)
                ownArmyList.Add(new UnitSummary { type = kv.Key, count = kv.Value });

            // Count own buildings
            var ownBuildingCounts = new Dictionary<string, int>();
            foreach (var b in mgr.AllBuildings)
            {
                if (b == null || b.ownerSlot != playerSlot) continue;
                string key = b.buildingType.ToString();
                ownBuildingCounts[key] = ownBuildingCounts.TryGetValue(key, out int c) ? c + 1 : 1;
            }
            var ownBuildingList = new List<BuildingSummary>();
            foreach (var kv in ownBuildingCounts)
                ownBuildingList.Add(new BuildingSummary { type = kv.Key, count = kv.Value });

            // Fog-of-war filtered visible enemies ONLY
            var visibleGroups = new Dictionary<string, VisibleEnemySummary>();
            foreach (var u in mgr.AllUnits)
            {
                if (u == null || u.ownerSlot == playerSlot) continue;
                if (!IsPointVisibleToPlayer(u.transform.position, playerSlot)) continue;

                string zone = RTSDefinitions.ClassifyZone(u.transform.position);
                string groupKey = $"{u.unitType}_{zone}";
                if (visibleGroups.TryGetValue(groupKey, out var existing))
                {
                    existing.count += 1;
                }
                else
                {
                    visibleGroups[groupKey] = new VisibleEnemySummary
                    {
                        type = u.unitType.ToString(),
                        count = 1,
                        zone = zone
                    };
                }
            }

            var unlocked = new List<string>(eco.UnlockedTech);
            var recent = mgr.GetRecentEventsForPlayer(playerSlot, 60);

            return new AiSafeSnapshot
            {
                match_id = mgr.MatchId,
                match_session = $"p{playerSlot}-{mgr.MatchId}",
                player_slot = playerSlot,
                resources = new AiResourceSnapshot
                {
                    wood = eco.Wood,
                    food = eco.Food,
                    gold = eco.Gold,
                    population = eco.Population,
                    population_cap = eco.PopulationCap
                },
                own_army = ownArmyList.ToArray(),
                own_buildings = ownBuildingList.ToArray(),
                visible_enemies = new List<VisibleEnemySummary>(visibleGroups.Values).ToArray(),
                unlocked_tech = unlocked.ToArray(),
                recent_events = recent.ToArray()
            };
        }
    }
}
