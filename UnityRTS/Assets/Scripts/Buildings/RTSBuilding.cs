using CSE377.RTS.Core;
using Photon.Pun;
using UnityEngine;

namespace CSE377.RTS.Buildings
{
    public class RTSBuilding : MonoBehaviourPun, IPunObservable
    {
        public int ownerSlot = 1;
        public BuildingType buildingType = BuildingType.TownCenter;
        public float maxHp = 1200f;
        public float currentHp = 1200f;
        public float visionRadius = 15f;

        private bool _isDestroyed;
        private Renderer[] _renderers;

        private void Awake()
        {
            _renderers = GetComponentsInChildren<Renderer>(true);
        }

        private void Start()
        {
            if (photonView != null && photonView.InstantiationData != null && photonView.InstantiationData.Length >= 2)
            {
                ownerSlot = (int)photonView.InstantiationData[0];
                buildingType = (BuildingType)(int)photonView.InstantiationData[1];
            }
            ApplyStatsAndTint();
            RTSGameManager.Instance?.RegisterBuilding(this);
        }

        private void OnDestroy()
        {
            RTSGameManager.Instance?.UnregisterBuilding(this);
        }

        public void ApplyStatsAndTint()
        {
            if (RTSDefinitions.Buildings.TryGetValue(buildingType, out var stats))
            {
                maxHp = stats.MaxHp;
                if (currentHp <= 0f || currentHp > maxHp)
                    currentHp = maxHp;
                visionRadius = stats.VisionRadius;
            }

            Color teamCol = RTSDefinitions.GetTeamColor(ownerSlot);
            foreach (var r in _renderers)
            {
                if (r != null && r.material != null)
                {
                    r.material.color = Color.Lerp(r.material.color, teamCol, 0.55f);
                }
            }
        }

        public void SetFogVisible(bool visible)
        {
            if (_renderers == null) return;
            foreach (var r in _renderers)
            {
                if (r != null) r.enabled = visible;
            }
        }

        public void TakeDamageAuthoritative(float amount, int attackerSlot)
        {
            if (_isDestroyed) return;
            if (PhotonNetwork.IsConnected && !PhotonNetwork.IsMasterClient) return;

            currentHp = Mathf.Max(0f, currentHp - amount);
            if (PhotonNetwork.IsConnected && photonView != null)
            {
                photonView.RPC(nameof(RpcSyncBuildingHp), RpcTarget.All, currentHp);
            }

            RTSGameManager.Instance?.RecordSafeEvent(ownerSlot, "UNDER_ATTACK", RTSDefinitions.ClassifyZone(transform.position));

            if (currentHp <= 0f)
            {
                _isDestroyed = true;
                if (buildingType == BuildingType.TownCenter)
                {
                    int winner = ownerSlot == 1 ? 2 : 1;
                    RTSGameManager.Instance?.DeclareMatchWinnerAuthoritative(winner);
                }
                if (PhotonNetwork.IsConnected && photonView != null)
                {
                    PhotonNetwork.Destroy(gameObject);
                }
                else
                {
                    Destroy(gameObject);
                }
            }
        }

        [PunRPC]
        private void RpcSyncBuildingHp(float hp)
        {
            currentHp = hp;
        }

        public void OnPhotonSerializeView(PhotonStream stream, PhotonMessageInfo info)
        {
            if (stream.IsWriting)
            {
                stream.SendNext(currentHp);
                stream.SendNext(ownerSlot);
            }
            else
            {
                currentHp = (float)stream.ReceiveNext();
                ownerSlot = (int)stream.ReceiveNext();
            }
        }
    }
}
