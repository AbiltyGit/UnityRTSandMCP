using System;
using System.Collections.Generic;
using CSE377.RTS.AI;
using CSE377.RTS.Buildings;
using CSE377.RTS.Units;
using Photon.Pun;
using UnityEngine;

namespace CSE377.RTS.Core
{
    public class PlayerEconomy
    {
        public int Wood = 250;
        public int Food = 250;
        public int Gold = 150;
        public int Population = 0;
        public int PopulationCap = 10;
        public HashSet<string> UnlockedTech = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    public struct RecordedEvent
    {
        public int PlayerSlot;
        public string Type;
        public string Zone;
        public float Timestamp;
    }

    /// <summary>
    /// Central RTS gameplay manager implementing Master Client Authority over Photon PUN 2.
    /// Both normal player UI commands and AI-approved ActionPlans pass through the exact same
    /// validation and authoritative RPC pipeline.
    /// </summary>
    public class RTSGameManager : MonoBehaviourPun
    {
        public static RTSGameManager Instance { get; private set; }

        public int LocalPlayerSlot { get; set; } = 1;
        public string MatchId { get; set; } = "cse377-match-01";
        public int WinnerSlot { get; private set; } = 0;
        public string LastStatusMessage { get; private set; } = "Ready.";

        public readonly List<RTSUnit> AllUnits = new List<RTSUnit>();
        public readonly List<RTSBuilding> AllBuildings = new List<RTSBuilding>();

        private readonly Dictionary<int, PlayerEconomy> _economies = new Dictionary<int, PlayerEconomy>
        {
            [1] = new PlayerEconomy(),
            [2] = new PlayerEconomy()
        };

        private readonly List<RecordedEvent> _events = new List<RecordedEvent>();

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        public PlayerEconomy GetEconomy(int slot)
        {
            if (!_economies.ContainsKey(slot)) _economies[slot] = new PlayerEconomy();
            return _economies[slot];
        }

        public bool HasTech(int slot, string techName) => GetEconomy(slot).UnlockedTech.Contains(techName);

        public void RegisterUnit(RTSUnit u)
        {
            if (!AllUnits.Contains(u)) AllUnits.Add(u);
            RecalculatePopulations();
        }

        public void UnregisterUnit(RTSUnit u)
        {
            AllUnits.Remove(u);
            RecalculatePopulations();
        }

        public void RegisterBuilding(RTSBuilding b)
        {
            if (!AllBuildings.Contains(b)) AllBuildings.Add(b);
            RecalculatePopulations();
        }

        public void UnregisterBuilding(RTSBuilding b)
        {
            AllBuildings.Remove(b);
            RecalculatePopulations();
        }

        public void RecalculatePopulations()
        {
            foreach (int slot in new[] { 1, 2 })
            {
                var eco = GetEconomy(slot);
                int pop = 0;
                int cap = 0;
                foreach (var u in AllUnits)
                {
                    if (u != null && u.ownerSlot == slot && RTSDefinitions.Units.TryGetValue(u.unitType, out var st))
                        pop += st.PopCost;
                }
                foreach (var b in AllBuildings)
                {
                    if (b != null && b.ownerSlot == slot && RTSDefinitions.Buildings.TryGetValue(b.buildingType, out var st))
                        cap += st.PopBonus;
                }
                eco.Population = pop;
                eco.PopulationCap = Mathf.Clamp(cap, 10, 50);
            }
        }

        public PlayerValidationState BuildValidationState(int slot)
        {
            RecalculatePopulations();
            var eco = GetEconomy(slot);
            var state = new PlayerValidationState
            {
                Wood = eco.Wood,
                Food = eco.Food,
                Gold = eco.Gold,
                Population = eco.Population,
                PopulationCap = eco.PopulationCap,
                UnlockedTech = new HashSet<string>(eco.UnlockedTech, StringComparer.OrdinalIgnoreCase)
            };
            foreach (var b in AllBuildings)
            {
                if (b != null && b.ownerSlot == slot)
                    state.OwnedBuildings.Add(b.buildingType.ToString());
            }
            return state;
        }

        public void RecordSafeEvent(int slot, string eventType, string zone)
        {
            _events.Add(new RecordedEvent
            {
                PlayerSlot = slot,
                Type = eventType,
                Zone = zone,
                Timestamp = Time.time
            });
            if (_events.Count > 50) _events.RemoveAt(0);
        }

        public List<RecentEventSummary> GetRecentEventsForPlayer(int slot, int maxSeconds)
        {
            var list = new List<RecentEventSummary>();
            for (int i = _events.Count - 1; i >= 0; i--)
            {
                var ev = _events[i];
                if (ev.PlayerSlot != slot) continue;
                int ago = Mathf.RoundToInt(Time.time - ev.Timestamp);
                if (ago <= maxSeconds)
                {
                    list.Add(new RecentEventSummary { type = ev.Type, zone = ev.Zone, seconds_ago = ago });
                    if (list.Count >= 6) break;
                }
            }
            return list;
        }

        public void AddResourceAuthoritative(int slot, ResourceType type, int amount)
        {
            if (PhotonNetwork.IsConnected && !PhotonNetwork.IsMasterClient) return;
            var eco = GetEconomy(slot);
            switch (type)
            {
                case ResourceType.Wood: eco.Wood += amount; break;
                case ResourceType.Food: eco.Food += amount; break;
                case ResourceType.Gold: eco.Gold += amount; break;
            }
            SyncEconomyToAll(slot);
        }

        private void SyncEconomyToAll(int slot)
        {
            var eco = GetEconomy(slot);
            string techCsv = string.Join(",", eco.UnlockedTech);
            if (PhotonNetwork.IsConnected && photonView != null)
            {
                photonView.RPC(nameof(RpcSyncEconomy), RpcTarget.All, slot, eco.Wood, eco.Food, eco.Gold, techCsv);
            }
        }

        [PunRPC]
        private void RpcSyncEconomy(int slot, int wood, int food, int gold, string techCsv)
        {
            var eco = GetEconomy(slot);
            eco.Wood = wood;
            eco.Food = food;
            eco.Gold = gold;
            eco.UnlockedTech.Clear();
            if (!string.IsNullOrEmpty(techCsv))
            {
                foreach (var t in techCsv.Split(','))
                {
                    if (!string.IsNullOrWhiteSpace(t)) eco.UnlockedTech.Add(t.Trim());
                }
            }
        }

        public void DeclareMatchWinnerAuthoritative(int winnerSlot)
        {
            if (WinnerSlot != 0) return;
            if (PhotonNetwork.IsConnected && photonView != null)
            {
                photonView.RPC(nameof(RpcMatchWinner), RpcTarget.All, winnerSlot);
            }
            else
            {
                RpcMatchWinner(winnerSlot);
            }
        }

        [PunRPC]
        private void RpcMatchWinner(int winnerSlot)
        {
            WinnerSlot = winnerSlot;
            LastStatusMessage = winnerSlot == LocalPlayerSlot ? "VICTORY! Enemy TownCenter destroyed." : "DEFEAT! Your TownCenter fell.";
        }

        // === AUTHORITATIVE PLAYER / AI COMMAND REQUESTS ===

        public void RequestTrainUnit(string unitType, int count = 1)
        {
            if (PhotonNetwork.IsConnected && photonView != null)
                photonView.RPC(nameof(RpcRequestTrainUnit), RpcTarget.MasterClient, LocalPlayerSlot, unitType, count);
            else
                RpcRequestTrainUnit(LocalPlayerSlot, unitType, count);
        }

        [PunRPC]
        private void RpcRequestTrainUnit(int slot, string unitType, int count)
        {
            var state = BuildValidationState(slot);
            var action = new AiAction { action_type = "TRAIN_UNIT", unit_type = unitType, count = count };
            var check = GameActionValidator.ValidateAction(action, state);
            if (!check.IsValid)
            {
                NotifyPlayer(slot, $"Train rejected: {check.Reason}");
                return;
            }

            if (!Enum.TryParse<UnitType>(unitType, true, out var uEnum)) return;
            var spec = GameActionValidator.UnitSpecs[unitType];
            var eco = GetEconomy(slot);
            eco.Wood -= spec.Wood * count;
            eco.Food -= spec.Food * count;
            eco.Gold -= spec.Gold * count;
            SyncEconomyToAll(slot);

            Vector3 spawnBase = FindSpawnAnchor(slot, spec.RequiredBuilding);
            for (int i = 0; i < count; i++)
            {
                Vector3 offset = new Vector3((i % 4) * 1.8f - 2.5f, 0f, (i / 4) * 1.8f + 2.5f);
                SpawnUnitAuthoritative(slot, uEnum, spawnBase + offset);
            }
            RecordSafeEvent(slot, $"TRAINED_{unitType.ToUpperInvariant()}", "Base");
            NotifyPlayer(slot, $"Trained {count}x {unitType}.");
        }

        public void RequestBuild(string buildingType, string zone = "Base")
        {
            if (PhotonNetwork.IsConnected && photonView != null)
                photonView.RPC(nameof(RpcRequestBuild), RpcTarget.MasterClient, LocalPlayerSlot, buildingType, zone);
            else
                RpcRequestBuild(LocalPlayerSlot, buildingType, zone);
        }

        [PunRPC]
        private void RpcRequestBuild(int slot, string buildingType, string zone)
        {
            var state = BuildValidationState(slot);
            var action = new AiAction { action_type = "BUILD", building_type = buildingType, count = 1, target_zone = zone };
            var check = GameActionValidator.ValidateAction(action, state);
            if (!check.IsValid)
            {
                NotifyPlayer(slot, $"Build rejected: {check.Reason}");
                return;
            }

            if (!Enum.TryParse<BuildingType>(buildingType, true, out var bEnum)) return;
            var spec = GameActionValidator.BuildingSpecs[buildingType];
            var eco = GetEconomy(slot);
            eco.Wood -= spec.Wood;
            eco.Gold -= spec.Gold;
            SyncEconomyToAll(slot);

            Vector3 anchor = RTSDefinitions.GetZoneWorldPosition(zone, slot);
            Vector3 offset = new Vector3(UnityEngine.Random.Range(-5f, 5f), 0f, UnityEngine.Random.Range(-5f, 5f));
            SpawnBuildingAuthoritative(slot, bEnum, anchor + offset);
            RecordSafeEvent(slot, $"BUILT_{buildingType.ToUpperInvariant()}", zone);
            NotifyPlayer(slot, $"Constructed {buildingType} near {zone}.");
        }

        public void RequestResearch(string techName)
        {
            if (PhotonNetwork.IsConnected && photonView != null)
                photonView.RPC(nameof(RpcRequestResearch), RpcTarget.MasterClient, LocalPlayerSlot, techName);
            else
                RpcRequestResearch(LocalPlayerSlot, techName);
        }

        [PunRPC]
        private void RpcRequestResearch(int slot, string techName)
        {
            var state = BuildValidationState(slot);
            var action = new AiAction { action_type = "RESEARCH", tech_name = techName };
            var check = GameActionValidator.ValidateAction(action, state);
            if (!check.IsValid)
            {
                NotifyPlayer(slot, $"Research rejected: {check.Reason}");
                return;
            }

            var spec = GameActionValidator.TechSpecs[techName];
            var eco = GetEconomy(slot);
            eco.Wood -= spec.Wood;
            eco.Food -= spec.Food;
            eco.Gold -= spec.Gold;
            eco.UnlockedTech.Add(techName);
            SyncEconomyToAll(slot);

            foreach (var u in AllUnits)
            {
                if (u != null && u.ownerSlot == slot) u.ApplyStatsAndTint();
            }
            RecordSafeEvent(slot, $"RESEARCHED_{techName.ToUpperInvariant()}", "Base");
            NotifyPlayer(slot, $"Researched {techName}!");
        }

        public void RequestMoveGroup(string targetZone)
        {
            if (PhotonNetwork.IsConnected && photonView != null)
                photonView.RPC(nameof(RpcRequestMoveGroup), RpcTarget.MasterClient, LocalPlayerSlot, targetZone);
            else
                RpcRequestMoveGroup(LocalPlayerSlot, targetZone);
        }

        [PunRPC]
        private void RpcRequestMoveGroup(int slot, string targetZone)
        {
            Vector3 center = RTSDefinitions.GetZoneWorldPosition(targetZone, slot);
            var military = new List<RTSUnit>();
            foreach (var u in AllUnits)
            {
                if (u != null && u.ownerSlot == slot && u.unitType != UnitType.Worker)
                    military.Add(u);
            }
            for (int i = 0; i < military.Count; i++)
            {
                int col = i % 4;
                int row = i / 4;
                Vector3 formPos = center + new Vector3((col - 1.5f) * 2.0f, 0f, (row - 1f) * 2.0f);
                military[i].IssueMove(formPos);
            }
            NotifyPlayer(slot, $"Moved {military.Count} military units to {targetZone}.");
        }

        /// <summary>
        /// Executes a human-approved ActionPlan ONLY after deterministic re-validation.
        /// </summary>
        public ValidationResult ExecuteApprovedAiPlan(RTSActionPlan plan)
        {
            var liveState = BuildValidationState(LocalPlayerSlot);
            var check = GameActionValidator.ValidatePlan(plan, liveState);
            if (!check.IsValid)
            {
                LastStatusMessage = $"Validator rejected plan: {check.Reason}";
                return check;
            }

            if (plan.actions == null) return ValidationResult.Ok();

            foreach (var act in plan.actions)
            {
                switch (act.action_type)
                {
                    case "TRAIN_UNIT":
                        RequestTrainUnit(act.unit_type, act.count);
                        break;
                    case "BUILD":
                        RequestBuild(act.building_type, string.IsNullOrEmpty(act.target_zone) ? "Base" : act.target_zone);
                        break;
                    case "RESEARCH":
                        RequestResearch(act.tech_name);
                        break;
                    case "MOVE_GROUP":
                        RequestMoveGroup(act.target_zone);
                        break;
                }
            }
            LastStatusMessage = $"AI plan approved & dispatched ({plan.actions.Length} actions).";
            return ValidationResult.Ok();
        }

        private void NotifyPlayer(int slot, string msg)
        {
            if (slot == LocalPlayerSlot) LastStatusMessage = msg;
        }

        private Vector3 FindSpawnAnchor(int slot, string buildingName)
        {
            foreach (var b in AllBuildings)
            {
                if (b != null && b.ownerSlot == slot &&
                    b.buildingType.ToString().Equals(buildingName, StringComparison.OrdinalIgnoreCase))
                {
                    return b.transform.position;
                }
            }
            return RTSDefinitions.GetZoneWorldPosition("Base", slot);
        }

        public GameObject SpawnUnitAuthoritative(int slot, UnitType type, Vector3 pos)
        {
            pos.y = 0f;
            string prefabPath = $"RTSPrefabs/Unit_{type}";
            object[] initData = { slot, (int)type };
            if (PhotonNetwork.IsConnected && PhotonNetwork.InRoom)
            {
                if (!PhotonNetwork.IsMasterClient) return null;
                return PhotonNetwork.InstantiateRoomObject(prefabPath, pos, Quaternion.identity, 0, initData);
            }
            var prefab = UnityEngine.Resources.Load<GameObject>(prefabPath);
            if (prefab == null) return null;
            var go = Instantiate(prefab, pos, Quaternion.identity);
            var unit = go.GetComponent<RTSUnit>();
            if (unit != null)
            {
                unit.ownerSlot = slot;
                unit.unitType = type;
                unit.ApplyStatsAndTint();
            }
            return go;
        }

        public GameObject SpawnBuildingAuthoritative(int slot, BuildingType type, Vector3 pos)
        {
            pos.y = 0f;
            string prefabPath = $"RTSPrefabs/Building_{type}";
            object[] initData = { slot, (int)type };
            if (PhotonNetwork.IsConnected && PhotonNetwork.InRoom)
            {
                if (!PhotonNetwork.IsMasterClient) return null;
                return PhotonNetwork.InstantiateRoomObject(prefabPath, pos, Quaternion.identity, 0, initData);
            }
            var prefab = UnityEngine.Resources.Load<GameObject>(prefabPath);
            if (prefab == null) return null;
            var go = Instantiate(prefab, pos, Quaternion.identity);
            var bld = go.GetComponent<RTSBuilding>();
            if (bld != null)
            {
                bld.ownerSlot = slot;
                bld.buildingType = type;
                bld.ApplyStatsAndTint();
            }
            return go;
        }

        private readonly System.Collections.Generic.HashSet<int> _spawnedSlots = new System.Collections.Generic.HashSet<int>();

        public void RequestSpawnStartingForces(int slot)
        {
            if (PhotonNetwork.IsConnected && photonView != null)
                photonView.RPC(nameof(RpcSpawnStartingForces), RpcTarget.MasterClient, slot);
            else
                RpcSpawnStartingForces(slot);
        }

        [PunRPC]
        private void RpcSpawnStartingForces(int slot)
        {
            if (PhotonNetwork.IsConnected && !PhotonNetwork.IsMasterClient) return;
            if (_spawnedSlots.Contains(slot)) return;
            _spawnedSlots.Add(slot);

            Vector3 basePos = RTSDefinitions.GetZoneWorldPosition("Base", slot);
            float dir = slot == 1 ? 1f : -1f;

            SpawnBuildingAuthoritative(slot, BuildingType.TownCenter, basePos);
            SpawnBuildingAuthoritative(slot, BuildingType.Barracks, basePos + new Vector3(5f * dir, 0f, 1f * dir));
            SpawnBuildingAuthoritative(slot, BuildingType.House, basePos + new Vector3(-4f * dir, 0f, 3f * dir));

            for (int i = 0; i < 3; i++)
                SpawnUnitAuthoritative(slot, UnitType.Worker, basePos + new Vector3((-2f + i * 2f) * dir, 0f, 4f * dir));
            for (int i = 0; i < 2; i++)
                SpawnUnitAuthoritative(slot, UnitType.Spearman, basePos + new Vector3((3f + i * 2f) * dir, 0f, 5f * dir));
            for (int i = 0; i < 2; i++)
                SpawnUnitAuthoritative(slot, UnitType.Archer, basePos + new Vector3((3f + i * 2f) * dir, 0f, 7f * dir));

            SyncEconomyToAll(slot);
        }
    }
}
