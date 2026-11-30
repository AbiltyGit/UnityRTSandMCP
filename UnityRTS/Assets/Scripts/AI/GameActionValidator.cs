using System;
using System.Collections.Generic;

namespace CSE377.RTS.AI
{
    public struct ValidationResult
    {
        public bool IsValid;
        public string Reason;

        public static ValidationResult Ok() => new ValidationResult { IsValid = true, Reason = "OK" };
        public static ValidationResult Fail(string reason) => new ValidationResult { IsValid = false, Reason = reason };
    }

    public struct CostSpec
    {
        public int Wood;
        public int Food;
        public int Gold;
        public int Population;
        public string RequiredBuilding;
        public string RequiredTech;
    }

    public class PlayerValidationState
    {
        public int Wood;
        public int Food;
        public int Gold;
        public int Population;
        public int PopulationCap;
        public HashSet<string> OwnedBuildings = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> UnlockedTech = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public PlayerValidationState Clone()
        {
            return new PlayerValidationState
            {
                Wood = Wood,
                Food = Food,
                Gold = Gold,
                Population = Population,
                PopulationCap = PopulationCap,
                OwnedBuildings = new HashSet<string>(OwnedBuildings, StringComparer.OrdinalIgnoreCase),
                UnlockedTech = new HashSet<string>(UnlockedTech, StringComparer.OrdinalIgnoreCase)
            };
        }
    }

    /// <summary>
    /// Deterministic gameplay validator executed immediately before Photon PUN 2 RPC dispatch.
    /// Guarantees that stale, malformed, or illegal AI proposals can never mutate game state.
    /// </summary>
    public static class GameActionValidator
    {
        public static readonly HashSet<string> AllowedActionTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "TRAIN_UNIT",
            "BUILD",
            "MOVE_GROUP",
            "RESEARCH"
        };

        public static readonly HashSet<string> AllowedZones = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "NorthGate",
            "SouthGate",
            "Center",
            "Base",
            "EastFlank",
            "WestFlank"
        };

        public static readonly Dictionary<string, CostSpec> UnitSpecs =
            new Dictionary<string, CostSpec>(StringComparer.OrdinalIgnoreCase)
            {
                ["Worker"] = new CostSpec { Food = 50, Wood = 0, Gold = 0, Population = 1, RequiredBuilding = "TownCenter" },
                ["Spearman"] = new CostSpec { Food = 60, Wood = 0, Gold = 20, Population = 1, RequiredBuilding = "Barracks" },
                ["Archer"] = new CostSpec { Food = 30, Wood = 50, Gold = 25, Population = 1, RequiredBuilding = "Barracks" },
                ["Cavalry"] = new CostSpec { Food = 80, Wood = 0, Gold = 60, Population = 2, RequiredBuilding = "Stable", RequiredTech = "AgeII" },
                ["Knight"] = new CostSpec { Food = 100, Wood = 0, Gold = 90, Population = 2, RequiredBuilding = "Stable", RequiredTech = "ReinforcedArmor" },
                ["Catapult"] = new CostSpec { Food = 0, Wood = 140, Gold = 110, Population = 3, RequiredBuilding = "Barracks", RequiredTech = "IronWeapons" }
            };

        public static readonly Dictionary<string, CostSpec> BuildingSpecs =
            new Dictionary<string, CostSpec>(StringComparer.OrdinalIgnoreCase)
            {
                ["Barracks"] = new CostSpec { Wood = 150, Food = 0, Gold = 0 },
                ["Stable"] = new CostSpec { Wood = 180, Food = 0, Gold = 50, RequiredTech = "AgeII" },
                ["House"] = new CostSpec { Wood = 80, Food = 0, Gold = 0 }
            };

        public static readonly Dictionary<string, CostSpec> TechSpecs =
            new Dictionary<string, CostSpec>(StringComparer.OrdinalIgnoreCase)
            {
                ["AgeII"] = new CostSpec { Food = 200, Wood = 150, Gold = 100, RequiredBuilding = "TownCenter" },
                ["IronWeapons"] = new CostSpec { Food = 100, Wood = 50, Gold = 150, RequiredBuilding = "Barracks", RequiredTech = "AgeII" },
                ["ReinforcedArmor"] = new CostSpec { Food = 120, Wood = 80, Gold = 120, RequiredBuilding = "Barracks", RequiredTech = "AgeII" },
                ["Wheelbarrow"] = new CostSpec { Food = 120, Wood = 100, Gold = 0, RequiredBuilding = "TownCenter" }
            };

        public static ValidationResult ValidateAction(AiAction action, PlayerValidationState state)
        {
            if (action == null)
                return ValidationResult.Fail("Null action");

            if (string.IsNullOrEmpty(action.action_type) || !AllowedActionTypes.Contains(action.action_type))
                return ValidationResult.Fail($"Unknown action type: '{action.action_type}'");

            switch (action.action_type)
            {
                case "TRAIN_UNIT":
                {
                    if (action.count < 1 || action.count > 20)
                        return ValidationResult.Fail($"Invalid unit count: {action.count} (must be 1..20)");
                    if (string.IsNullOrEmpty(action.unit_type) || !UnitSpecs.TryGetValue(action.unit_type, out var spec))
                        return ValidationResult.Fail($"Unknown unit type: '{action.unit_type}'");
                    if (!string.IsNullOrEmpty(spec.RequiredBuilding) && !state.OwnedBuildings.Contains(spec.RequiredBuilding))
                        return ValidationResult.Fail($"Required building missing: {spec.RequiredBuilding}");
                    if (!string.IsNullOrEmpty(spec.RequiredTech) && !state.UnlockedTech.Contains(spec.RequiredTech))
                        return ValidationResult.Fail($"Required technology missing: {spec.RequiredTech}");

                    int needW = spec.Wood * action.count;
                    int needF = spec.Food * action.count;
                    int needG = spec.Gold * action.count;
                    int needP = spec.Population * action.count;

                    if (state.Wood < needW || state.Food < needF || state.Gold < needG)
                        return ValidationResult.Fail($"Insufficient resources for {action.count}x {action.unit_type}");
                    if (state.Population + needP > state.PopulationCap)
                        return ValidationResult.Fail($"Population cap exceeded ({state.Population + needP}/{state.PopulationCap})");

                    state.Wood -= needW;
                    state.Food -= needF;
                    state.Gold -= needG;
                    state.Population += needP;
                    return ValidationResult.Ok();
                }

                case "BUILD":
                {
                    int cnt = action.count <= 0 ? 1 : action.count;
                    if (cnt < 1 || cnt > 5)
                        return ValidationResult.Fail($"Invalid building count: {cnt}");
                    if (string.IsNullOrEmpty(action.building_type) || !BuildingSpecs.TryGetValue(action.building_type, out var spec))
                        return ValidationResult.Fail($"Unknown building type: '{action.building_type}'");
                    if (!string.IsNullOrEmpty(spec.RequiredTech) && !state.UnlockedTech.Contains(spec.RequiredTech))
                        return ValidationResult.Fail($"Required technology missing: {spec.RequiredTech}");

                    int needW = spec.Wood * cnt;
                    int needG = spec.Gold * cnt;
                    if (state.Wood < needW || state.Gold < needG)
                        return ValidationResult.Fail($"Insufficient resources to build {action.building_type}");

                    state.Wood -= needW;
                    state.Gold -= needG;
                    state.OwnedBuildings.Add(action.building_type);
                    return ValidationResult.Ok();
                }

                case "RESEARCH":
                {
                    if (string.IsNullOrEmpty(action.tech_name) || !TechSpecs.TryGetValue(action.tech_name, out var spec))
                        return ValidationResult.Fail($"Unknown technology: '{action.tech_name}'");
                    if (state.UnlockedTech.Contains(action.tech_name))
                        return ValidationResult.Fail($"Technology already unlocked: {action.tech_name}");
                    if (!string.IsNullOrEmpty(spec.RequiredBuilding) && !state.OwnedBuildings.Contains(spec.RequiredBuilding))
                        return ValidationResult.Fail($"Required building missing: {spec.RequiredBuilding}");
                    if (!string.IsNullOrEmpty(spec.RequiredTech) && !state.UnlockedTech.Contains(spec.RequiredTech))
                        return ValidationResult.Fail($"Prerequisite tech missing: {spec.RequiredTech}");
                    if (state.Wood < spec.Wood || state.Food < spec.Food || state.Gold < spec.Gold)
                        return ValidationResult.Fail($"Insufficient resources to research {action.tech_name}");

                    state.Wood -= spec.Wood;
                    state.Food -= spec.Food;
                    state.Gold -= spec.Gold;
                    state.UnlockedTech.Add(action.tech_name);
                    return ValidationResult.Ok();
                }

                case "MOVE_GROUP":
                {
                    if (string.IsNullOrEmpty(action.target_zone) || !AllowedZones.Contains(action.target_zone))
                        return ValidationResult.Fail($"Unknown target zone: '{action.target_zone}'");
                    return ValidationResult.Ok();
                }

                default:
                    return ValidationResult.Fail($"Unsupported action: '{action.action_type}'");
            }
        }

        public static ValidationResult ValidatePlan(RTSActionPlan plan, PlayerValidationState liveState)
        {
            if (plan == null)
                return ValidationResult.Fail("ActionPlan is null");
            if (plan.actions == null || plan.actions.Length == 0)
                return ValidationResult.Ok();
            if (plan.actions.Length > 8)
                return ValidationResult.Fail("ActionPlan exceeds maximum of 8 actions");

            var simState = liveState.Clone();
            for (int i = 0; i < plan.actions.Length; i++)
            {
                var res = ValidateAction(plan.actions[i], simState);
                if (!res.IsValid)
                    return ValidationResult.Fail($"Action [{i + 1}] rejected: {res.Reason}");
            }
            return ValidationResult.Ok();
        }
    }
}
