using CSE377.RTS.Core;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace CSE377.RTS.Networking
{
    /// <summary>
    /// Handles Photon PUN 2 connection, room matchmaking (2 players), and initial base spawning.
    /// Also supports one-click Solo Demo Mode for quick single-machine AI/Fog-of-War verification.
    /// </summary>
    public class PhotonNetworkManager : MonoBehaviourPunCallbacks
    {
        public static PhotonNetworkManager Instance { get; private set; }

        public string roomName = "CSE377_RTS_Match";
        public string ConnectionStatus { get; private set; } = "Disconnected";
        private bool _spawnedLocalBase;

        private void Awake()
        {
            Instance = this;
        }

        private void Start()
        {
            ConnectToPhoton();
        }

        public void ConnectToPhoton()
        {
            if (PhotonNetwork.IsConnected) return;
            ConnectionStatus = "Connecting to Photon PUN 2...";
            PhotonNetwork.AutomaticallySyncScene = true;
            PhotonNetwork.ConnectUsingSettings();
        }

        public override void OnConnectedToMaster()
        {
            ConnectionStatus = "Connected to Master. Joining room...";
            var opts = new RoomOptions { MaxPlayers = 2 };
            PhotonNetwork.JoinOrCreateRoom(roomName, opts, TypedLobby.Default);
        }

        public override void OnJoinedRoom()
        {
            int slot = PhotonNetwork.IsMasterClient ? 1 : 2;
            RTSGameManager.Instance.LocalPlayerSlot = slot;
            RTSGameManager.Instance.MatchId = PhotonNetwork.CurrentRoom.Name;
            ConnectionStatus = $"In Room '{PhotonNetwork.CurrentRoom.Name}' | Player {slot} ({(PhotonNetwork.IsMasterClient ? "Master" : "Client")}) | Players: {PhotonNetwork.CurrentRoom.PlayerCount}/2";

            if (!_spawnedLocalBase)
            {
                _spawnedLocalBase = true;
                RTSGameManager.Instance.RequestSpawnStartingForces(slot);
            }

            FocusCameraOnBase(slot);
        }

        public override void OnPlayerEnteredRoom(Player newPlayer)
        {
            ConnectionStatus = $"In Room '{PhotonNetwork.CurrentRoom.Name}' | Player {RTSGameManager.Instance.LocalPlayerSlot} | Players: {PhotonNetwork.CurrentRoom.PlayerCount}/2";
        }

        public override void OnDisconnected(DisconnectCause cause)
        {
            ConnectionStatus = $"Disconnected ({cause}). Use Solo Demo or Reconnect.";
        }

        public void StartSoloDemoMatch()
        {
            if (PhotonNetwork.IsConnected) PhotonNetwork.Disconnect();
            RTSGameManager.Instance.LocalPlayerSlot = 1;
            RTSGameManager.Instance.MatchId = "solo-demo-01";
            ConnectionStatus = "Solo Demo Mode (Player 1 vs AI Dummy Base + NorthGate Cavalry)";
            if (!_spawnedLocalBase)
            {
                _spawnedLocalBase = true;
                RTSGameManager.Instance.RequestSpawnStartingForces(1);
                RTSGameManager.Instance.RequestSpawnStartingForces(2);
                // Spawn 3 visible enemy Cavalry near NorthGate + hidden enemy base at NE
                for (int i = 0; i < 3; i++)
                {
                    RTSGameManager.Instance.SpawnUnitAuthoritative(
                        2, UnitType.Cavalry, new Vector3(-2f + i * 2f, 0f, 11f));
                }
                FocusCameraOnBase(1);
            }
        }

        private void FocusCameraOnBase(int slot)
        {
            var cam = Camera.main;
            if (cam == null) return;
            Vector3 basePos = RTSDefinitions.GetZoneWorldPosition("Base", slot);
            cam.transform.position = new Vector3(basePos.x, 22f, basePos.z - 14f);
            cam.transform.rotation = Quaternion.Euler(52f, 0f, 0f);
        }
    }
}
