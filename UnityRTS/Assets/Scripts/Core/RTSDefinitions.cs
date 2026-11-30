using System;
using System.Collections.Generic;
using UnityEngine;

namespace CSE377.RTS.Core
{
    public enum ResourceType
    {
        Wood,
        Food,
        Gold
    }

    public enum UnitType
    {
        Worker,
        Spearman,
        Archer,
        Cavalry
    }

    public enum BuildingType
    {
        TownCenter,
        Barracks,
        Stable,
        House
    }

    public struct UnitStats
    {
        public string Name;
        public int FoodCost;
        public int WoodCost;
        public int GoldCost;
        public int PopCost;
        public float MaxHp;
        public float Damage;
        public float Armor;
        public float MoveSpeed;
        public float AttackRange;
        public float AttackCooldown;
        public float VisionRadius;
        public string TrainedAt;
        public string RequiredTech;
    }

    public struct BuildingStats
    {
        public string Name;
        public int WoodCost;
        public int GoldCost;
        public float MaxHp;
        public float VisionRadius;
        public int PopBonus;
        public string RequiredTech;
    }

    public static class RTSDefinitions
    {
        public static readonly Dictionary<UnitType, UnitStats> Units = new Dictionary<UnitType, UnitStats>
        {
            [UnitType.Worker] = new UnitStats
            {
                Name = "Worker", FoodCost = 50, WoodCost = 0, GoldCost = 0, PopCost = 1,
                MaxHp = 45f, Damage = 4f, Armor = 0f, MoveSpeed = 4.2f,
                AttackRange = 1.8f, AttackCooldown = 1.2f, VisionRadius = 10f,
                TrainedAt = "TownCenter", RequiredTech = ""
            },
            [UnitType.Spearman] = new UnitStats
            {
                Name = "Spearman", FoodCost = 60, WoodCost = 0, GoldCost = 20, PopCost = 1,
                MaxHp = 85f, Damage = 12f, Armor = 1f, MoveSpeed = 4.5f,
                AttackRange = 2.0f, AttackCooldown = 1.0f, VisionRadius = 12f,
                TrainedAt = "Barracks", RequiredTech = ""
            },
            [UnitType.Archer] = new UnitStats
            {
                Name = "Archer", FoodCost = 30, WoodCost = 50, GoldCost = 25, PopCost = 1,
                MaxHp = 60f, Damage = 14f, Armor = 0f, MoveSpeed = 4.6f,
                AttackRange = 9.5f, AttackCooldown = 1.15f, VisionRadius = 14f,
                TrainedAt = "Barracks", RequiredTech = ""
            },
            [UnitType.Cavalry] = new UnitStats
            {
                Name = "Cavalry", FoodCost = 80, WoodCost = 0, GoldCost = 60, PopCost = 2,
                MaxHp = 130f, Damage = 18f, Armor = 2f, MoveSpeed = 6.8f,
                AttackRange = 2.2f, AttackCooldown = 0.95f, VisionRadius = 15f,
                TrainedAt = "Stable", RequiredTech = "AgeII"
            }
        };

        public static readonly Dictionary<BuildingType, BuildingStats> Buildings = new Dictionary<BuildingType, BuildingStats>
        {
            [BuildingType.TownCenter] = new BuildingStats
            {
                Name = "TownCenter", WoodCost = 350, GoldCost = 150, MaxHp = 1200f, VisionRadius = 18f, PopBonus = 10
            },
            [BuildingType.Barracks] = new BuildingStats
            {
                Name = "Barracks", WoodCost = 150, GoldCost = 0, MaxHp = 600f, VisionRadius = 12f, PopBonus = 0
            },
            [BuildingType.Stable] = new BuildingStats
            {
                Name = "Stable", WoodCost = 180, GoldCost = 50, MaxHp = 600f, VisionRadius = 12f, PopBonus = 0, RequiredTech = "AgeII"
            },
            [BuildingType.House] = new BuildingStats
            {
                Name = "House", WoodCost = 80, GoldCost = 0, MaxHp = 300f, VisionRadius = 8f, PopBonus = 6
            }
        };

        public static float GetCounterMultiplier(UnitType attacker, UnitType defender)
        {
            if (attacker == UnitType.Spearman && defender == UnitType.Cavalry) return 1.75f;
            if (attacker == UnitType.Archer && defender == UnitType.Spearman) return 1.50f;
            if (attacker == UnitType.Cavalry && defender == UnitType.Archer) return 1.60f;
            return 1.0f;
        }

        public static Vector3 GetZoneWorldPosition(string zone, int playerSlot)
        {
            string z = (zone ?? "Center").Trim().ToLowerInvariant();
            switch (z)
            {
                case "northgate": return new Vector3(0f, 0f, 12f);
                case "southgate": return new Vector3(0f, 0f, -12f);
                case "eastflank": return new Vector3(14f, 0f, 0f);
                case "westflank": return new Vector3(-14f, 0f, 0f);
                case "base": return playerSlot == 1 ? new Vector3(-18f, 0f, -18f) : new Vector3(18f, 0f, 18f);
                default: return Vector3.zero;
            }
        }

        public static string ClassifyZone(Vector3 pos)
        {
            if (pos.z > 7f) return "NorthGate";
            if (pos.z < -7f) return "SouthGate";
            if (pos.x > 8f) return "EastFlank";
            if (pos.x < -8f) return "WestFlank";
            return "Center";
        }

        public static Color GetTeamColor(int ownerSlot)
        {
            return ownerSlot == 1
                ? new Color(0.18f, 0.48f, 0.92f) // Blue team (Player 1)
                : new Color(0.88f, 0.22f, 0.22f); // Red team (Player 2)
        }
    }
}
