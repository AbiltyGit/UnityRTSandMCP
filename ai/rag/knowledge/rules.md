# CSE-377 RTS Game Rules and Strategic Knowledge

## rule_population_v1: Population and Housing Rules
Every player starts with a TownCenter providing 10 population capacity. Each House costs 80 wood and adds +6 population capacity up to a maximum cap of 50. Workers, Spearmen, and Archers consume 1 population each; Cavalry and Knights consume 2 population each; Catapults consume 3 population each. Training fails if current population plus requested unit population exceeds the cap.

## rule_buildings_v1: Building Prerequisites and Costs
- **TownCenter**: Starting headquarters (HP 1200). Trains Workers and researches AgeII and Wheelbarrow.
- **Barracks**: Costs 150 wood, 0 food, 0 gold (HP 600). Required to train Spearmen, Archers, and Catapults, and to research IronWeapons and ReinforcedArmor.
- **Stable**: Costs 180 wood, 0 food, 50 gold (HP 600). Requires AgeII. Required to train Cavalry and Knights.
- **House**: Costs 80 wood, 0 food, 0 gold (HP 300). Increases population capacity by +6.

## rule_resources_v1: Resource Gathering and Economy Rules
There are three resources: wood (forests), food (berry bushes/farms), and gold (gold mines). Workers automatically harvest from an assigned resource node and deposit at the nearest TownCenter. Starting resources are 250 wood, 250 food, and 150 gold. Maintaining steady worker production (4 to 6 workers early) is crucial before investing heavily in Age II or Iron Weapons.

## rule_combat_counters_v1: Combat and Unit Counter Triangle
Combat follows a clear rock-paper-scissors counter matrix:
- **Spearman beats Cavalry** (+75% bonus damage). Train Spearmen when visible enemy Cavalry threaten your gates or workers.
- **Archer beats Spearman** (+50% bonus damage, ranged advantage). Use Archers to clear enemy Spearman lines.
- **Cavalry beats Archer** (+60% bonus damage, high speed). Flank exposed Archers and Workers with Cavalry.
- Defending near your own base shortens reinforcement distance and protects your economy.

## rule_fog_and_win_v1: Fog-of-War and Match Win Condition
Each player only sees map areas within the vision radius of their own units and buildings. Enemy units, buildings, and resources outside visible areas are strictly hidden by Fog-of-War and are never accessible to the player or the AI Strategic Commander. The match is won immediately when the opponent's TownCenter is destroyed (HP reaches 0).
