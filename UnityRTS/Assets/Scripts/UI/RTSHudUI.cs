using CSE377.RTS.Combat;
using CSE377.RTS.Core;
using CSE377.RTS.Networking;
using UnityEngine;

namespace CSE377.RTS.UI
{
    public class RTSHudUI : MonoBehaviour
    {
        private void OnGUI()
        {
            var mgr = RTSGameManager.Instance;
            if (mgr == null) return;
            var eco = mgr.GetEconomy(mgr.LocalPlayerSlot);

            int visibleEnemyUnits = 0;
            if (VisibilityService.Instance != null)
            {
                foreach (var u in mgr.AllUnits)
                {
                    if (u != null && u.ownerSlot != mgr.LocalPlayerSlot &&
                        VisibilityService.Instance.IsPointVisibleToPlayer(u.transform.position, mgr.LocalPlayerSlot))
                    {
                        visibleEnemyUnits++;
                    }
                }
            }

            // Top Resource & Networking Status Bar
            GUI.Box(new Rect(8, 6, Screen.width - 170, 36), "");
            string techList = eco.UnlockedTech.Count > 0 ? string.Join(", ", eco.UnlockedTech) : "Age I";
            string netInfo = PhotonNetworkManager.Instance != null ? PhotonNetworkManager.Instance.ConnectionStatus : "Local";
            GUI.Label(
                new Rect(18, 12, Screen.width - 190, 26),
                $"<b>P{mgr.LocalPlayerSlot}</b> | W:<b>{eco.Wood}</b> F:<b>{eco.Food}</b> G:<b>{eco.Gold}</b> Pop:<b>{eco.Population}/{eco.PopulationCap}</b> | Tech:<b>{techList}</b> | Visible Enemies:<b>{visibleEnemyUnits}</b> (FoW) | {netInfo}"
            );

            // Win / Lose Banner
            if (mgr.WinnerSlot != 0)
            {
                Rect banner = new Rect(Screen.width * 0.5f - 260, Screen.height * 0.5f - 60, 520, 120);
                GUI.Box(banner, "");
                var bannerStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    wordWrap = true,
                    richText = true,
                    fontSize = 22
                };
                GUI.Label(
                    new Rect(banner.x + 20, banner.y + 12, banner.width - 40, banner.height - 24),
                    $"<b>{mgr.LastStatusMessage}</b>",
                    bannerStyle
                );
            }

            // Bottom Command Bar
            Rect bot = new Rect(8, Screen.height - 96, Screen.width - 16, 88);
            GUI.Box(bot, "");

            GUILayout.BeginArea(new Rect(bot.x + 10, bot.y + 6, bot.width - 20, bot.height - 12));
            GUILayout.Label($"Status: {mgr.LastStatusMessage}   |   Controls: WASD/Arrows pan, Left-Drag select, Right-Click move/gather/attack");

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Train Worker (50F)", GUILayout.Height(26))) mgr.RequestTrainUnit("Worker", 1);
            if (GUILayout.Button("Train Spearman (60F 20G)", GUILayout.Height(26))) mgr.RequestTrainUnit("Spearman", 1);
            if (GUILayout.Button("Train Archer (30F 50W 25G)", GUILayout.Height(26))) mgr.RequestTrainUnit("Archer", 1);
            if (GUILayout.Button("Train Cavalry (80F 60G)", GUILayout.Height(26))) mgr.RequestTrainUnit("Cavalry", 1);
            GUILayout.Space(10);
            if (GUILayout.Button("Build House (80W)", GUILayout.Height(26))) mgr.RequestBuild("House", "Base");
            if (GUILayout.Button("Build Barracks (150W)", GUILayout.Height(26))) mgr.RequestBuild("Barracks", "Base");
            if (GUILayout.Button("Build Stable (180W 50G)", GUILayout.Height(26))) mgr.RequestBuild("Stable", "Base");
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Research AgeII (200F 150W 100G)", GUILayout.Height(24))) mgr.RequestResearch("AgeII");
            if (GUILayout.Button("Research IronWeapons (100F 50W 150G)", GUILayout.Height(24))) mgr.RequestResearch("IronWeapons");
            if (GUILayout.Button("Research Wheelbarrow (120F 100W)", GUILayout.Height(24))) mgr.RequestResearch("Wheelbarrow");
            GUILayout.Space(10);
            if (GUILayout.Button("Solo Demo Match", GUILayout.Height(24))) PhotonNetworkManager.Instance?.StartSoloDemoMatch();
            if (GUILayout.Button("Reconnect Photon", GUILayout.Height(24))) PhotonNetworkManager.Instance?.ConnectToPhoton();
            GUILayout.EndHorizontal();

            GUILayout.EndArea();
        }
    }
}
