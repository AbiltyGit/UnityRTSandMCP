using CSE377.RTS.Buildings;
using CSE377.RTS.Core;
using CSE377.RTS.Resources;
using Photon.Pun;
using UnityEngine;

namespace CSE377.RTS.Units
{
    public class RTSUnit : MonoBehaviourPun, IPunObservable
    {
        public int ownerSlot = 1;
        public UnitType unitType = UnitType.Spearman;
        public float maxHp = 85f;
        public float currentHp = 85f;
        public float damage = 12f;
        public float armor = 1f;
        public float moveSpeed = 4.5f;
        public float attackRange = 2.0f;
        public float attackCooldown = 1.0f;
        public float visionRadius = 12f;

        private Vector3 _moveTarget;
        private bool _hasMoveTarget;
        private RTSUnit _attackUnitTarget;
        private RTSBuilding _attackBuildingTarget;
        private ResourceNode _gatherNode;
        private float _gatherTimer;
        private float _attackTimer;
        private bool _isSelected;
        private bool _isDead;

        private Vector3 _networkPos;
        private Renderer[] _renderers;
        private GameObject _selectionRing;

        private void Awake()
        {
            _renderers = GetComponentsInChildren<Renderer>(true);
            _networkPos = transform.position;
            CreateSelectionRing();
        }

        private void Start()
        {
            if (photonView != null && photonView.InstantiationData != null && photonView.InstantiationData.Length >= 2)
            {
                ownerSlot = (int)photonView.InstantiationData[0];
                unitType = (UnitType)(int)photonView.InstantiationData[1];
            }
            ApplyStatsAndTint();
            RTSGameManager.Instance?.RegisterUnit(this);
        }

        private void OnDestroy()
        {
            RTSGameManager.Instance?.UnregisterUnit(this);
        }

        private void CreateSelectionRing()
        {
            _selectionRing = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            _selectionRing.name = "SelectionRing";
            Destroy(_selectionRing.GetComponent<Collider>());
            _selectionRing.transform.SetParent(transform, false);
            _selectionRing.transform.localPosition = new Vector3(0f, 0.05f, 0f);
            _selectionRing.transform.localScale = new Vector3(1.4f, 0.03f, 1.4f);
            var r = _selectionRing.GetComponent<Renderer>();
            if (r != null) r.material.color = Color.green;
            _selectionRing.SetActive(false);
        }

        public void SetSelected(bool selected)
        {
            _isSelected = selected;
            if (_selectionRing != null) _selectionRing.SetActive(selected);
        }

        public bool IsSelected => _isSelected;

        public void ApplyStatsAndTint()
        {
            if (RTSDefinitions.Units.TryGetValue(unitType, out var stats))
            {
                bool hasArmorTech = RTSGameManager.Instance != null &&
                                    RTSGameManager.Instance.HasTech(ownerSlot, "ReinforcedArmor");
                bool hasWeaponTech = RTSGameManager.Instance != null &&
                                     RTSGameManager.Instance.HasTech(ownerSlot, "IronWeapons");

                maxHp = stats.MaxHp * (hasArmorTech ? 1.2f : 1.0f);
                if (currentHp <= 0f || currentHp > maxHp) currentHp = maxHp;
                damage = stats.Damage * (hasWeaponTech ? 1.25f : 1.0f);
                armor = stats.Armor;
                moveSpeed = stats.MoveSpeed;
                attackRange = stats.AttackRange;
                attackCooldown = stats.AttackCooldown;
                visionRadius = stats.VisionRadius;
            }

            Color teamCol = RTSDefinitions.GetTeamColor(ownerSlot);
            foreach (var r in _renderers)
            {
                if (r != null && r.gameObject != _selectionRing && r.material != null)
                {
                    r.material.color = teamCol;
                }
            }
        }

        public void SetFogVisible(bool visible)
        {
            if (_renderers == null) return;
            foreach (var r in _renderers)
            {
                if (r != null && r.gameObject != _selectionRing)
                    r.enabled = visible;
            }
            if (!visible && _selectionRing != null)
                _selectionRing.SetActive(false);
        }

        public void IssueMove(Vector3 worldPos)
        {
            worldPos.y = 0f;
            if (PhotonNetwork.IsConnected && photonView != null)
            {
                photonView.RPC(nameof(RpcSetMoveTarget), RpcTarget.MasterClient, worldPos);
            }
            else
            {
                RpcSetMoveTarget(worldPos);
            }
        }

        [PunRPC]
        private void RpcSetMoveTarget(Vector3 worldPos)
        {
            _moveTarget = worldPos;
            _hasMoveTarget = true;
            _attackUnitTarget = null;
            _attackBuildingTarget = null;
            _gatherNode = null;
        }

        public void IssueGather(ResourceNode node)
        {
            if (unitType != UnitType.Worker || node == null) return;
            if (PhotonNetwork.IsConnected && photonView != null)
            {
                photonView.RPC(nameof(RpcIssueGatherAtPos), RpcTarget.MasterClient, node.transform.position);
            }
            else
            {
                _gatherNode = node;
                _attackUnitTarget = null;
                _attackBuildingTarget = null;
                _hasMoveTarget = false;
            }
        }

        [PunRPC]
        private void RpcIssueGatherAtPos(Vector3 nodePos)
        {
            ResourceNode closest = null;
            float best = 4.0f;
            foreach (var n in FindObjectsByType<ResourceNode>(FindObjectsSortMode.None))
            {
                if (n == null || !n.gameObject.activeInHierarchy) continue;
                float d = Vector3.Distance(n.transform.position, nodePos);
                if (d < best) { best = d; closest = n; }
            }
            if (closest != null)
            {
                _gatherNode = closest;
                _attackUnitTarget = null;
                _attackBuildingTarget = null;
                _hasMoveTarget = false;
            }
        }

        public void IssueAttackUnit(RTSUnit target)
        {
            if (target == null || target.ownerSlot == ownerSlot) return;
            if (PhotonNetwork.IsConnected && photonView != null && target.photonView != null)
            {
                photonView.RPC(nameof(RpcIssueAttackUnitByViewId), RpcTarget.MasterClient, target.photonView.ViewID);
            }
            else
            {
                _attackUnitTarget = target;
                _attackBuildingTarget = null;
                _gatherNode = null;
                _hasMoveTarget = false;
            }
        }

        [PunRPC]
        private void RpcIssueAttackUnitByViewId(int targetViewId)
        {
            var pv = PhotonView.Find(targetViewId);
            if (pv == null) return;
            var target = pv.GetComponent<RTSUnit>();
            if (target == null || target.ownerSlot == ownerSlot) return;
            _attackUnitTarget = target;
            _attackBuildingTarget = null;
            _gatherNode = null;
            _hasMoveTarget = false;
        }

        public void IssueAttackBuilding(RTSBuilding target)
        {
            if (target == null || target.ownerSlot == ownerSlot) return;
            if (PhotonNetwork.IsConnected && photonView != null && target.photonView != null)
            {
                photonView.RPC(nameof(RpcIssueAttackBuildingByViewId), RpcTarget.MasterClient, target.photonView.ViewID);
            }
            else
            {
                _attackBuildingTarget = target;
                _attackUnitTarget = null;
                _gatherNode = null;
                _hasMoveTarget = false;
            }
        }

        [PunRPC]
        private void RpcIssueAttackBuildingByViewId(int targetViewId)
        {
            var pv = PhotonView.Find(targetViewId);
            if (pv == null) return;
            var target = pv.GetComponent<RTSBuilding>();
            if (target == null || target.ownerSlot == ownerSlot) return;
            _attackBuildingTarget = target;
            _attackUnitTarget = null;
            _gatherNode = null;
            _hasMoveTarget = false;
        }

        private bool IsAuthoritativeHere => !PhotonNetwork.IsConnected || PhotonNetwork.IsMasterClient;

        private void Update()
        {
            if (_isDead) return;

            if (!IsAuthoritativeHere)
            {
                transform.position = Vector3.Lerp(transform.position, _networkPos, Time.deltaTime * 10f);
                return;
            }

            _attackTimer -= Time.deltaTime;

            if (unitType == UnitType.Worker && _gatherNode != null && _gatherNode.gameObject.activeInHierarchy)
            {
                UpdateGathering();
                return;
            }

            if (_attackUnitTarget != null)
            {
                UpdateAttackUnit();
                return;
            }

            if (_attackBuildingTarget != null)
            {
                UpdateAttackBuilding();
                return;
            }

            if (_hasMoveTarget)
            {
                MoveToward(_moveTarget, 0.4f);
                if (Vector3.Distance(transform.position, _moveTarget) <= 0.5f)
                    _hasMoveTarget = false;
            }
            else if (unitType != UnitType.Worker)
            {
                AcquireNearbyEnemy();
            }
        }

        private void MoveToward(Vector3 target, float stopDist)
        {
            Vector3 flatTarget = new Vector3(target.x, transform.position.y, target.z);
            Vector3 delta = flatTarget - transform.position;
            if (delta.magnitude <= stopDist) return;
            Vector3 dir = delta.normalized;
            transform.position += dir * (moveSpeed * Time.deltaTime);
            transform.forward = Vector3.Lerp(transform.forward, dir, Time.deltaTime * 10f);
        }

        private void UpdateGathering()
        {
            float dist = Vector3.Distance(transform.position, _gatherNode.transform.position);
            if (dist > 2.4f)
            {
                MoveToward(_gatherNode.transform.position, 2.0f);
                return;
            }

            _gatherTimer += Time.deltaTime;
            bool hasWheelbarrow = RTSGameManager.Instance != null &&
                                  RTSGameManager.Instance.HasTech(ownerSlot, "Wheelbarrow");
            float interval = hasWheelbarrow ? 1.5f : 2.0f;
            if (_gatherTimer >= interval)
            {
                _gatherTimer = 0f;
                int yieldAmt = hasWheelbarrow ? 14 : 10;
                int harvested = _gatherNode.Harvest(yieldAmt);
                if (harvested > 0)
                {
                    RTSGameManager.Instance?.AddResourceAuthoritative(ownerSlot, _gatherNode.resourceType, harvested);
                }
            }
        }

        private void AcquireNearbyEnemy()
        {
            var mgr = RTSGameManager.Instance;
            if (mgr == null) return;

            float bestDist = visionRadius * 0.85f;
            RTSUnit bestUnit = null;
            foreach (var u in mgr.AllUnits)
            {
                if (u == null || u.ownerSlot == ownerSlot || u._isDead) continue;
                float d = Vector3.Distance(transform.position, u.transform.position);
                if (d < bestDist)
                {
                    bestDist = d;
                    bestUnit = u;
                }
            }
            if (bestUnit != null)
            {
                _attackUnitTarget = bestUnit;
                return;
            }

            foreach (var b in mgr.AllBuildings)
            {
                if (b == null || b.ownerSlot == ownerSlot) continue;
                float d = Vector3.Distance(transform.position, b.transform.position);
                if (d < bestDist)
                {
                    _attackBuildingTarget = b;
                    return;
                }
            }
        }

        private void UpdateAttackUnit()
        {
            if (_attackUnitTarget == null || _attackUnitTarget._isDead)
            {
                _attackUnitTarget = null;
                return;
            }

            float dist = Vector3.Distance(transform.position, _attackUnitTarget.transform.position);
            if (dist > attackRange)
            {
                MoveToward(_attackUnitTarget.transform.position, attackRange * 0.85f);
                return;
            }

            if (_attackTimer <= 0f)
            {
                _attackTimer = attackCooldown;
                float mult = RTSDefinitions.GetCounterMultiplier(unitType, _attackUnitTarget.unitType);
                float dmg = Mathf.Max(2f, damage * mult - _attackUnitTarget.armor);
                _attackUnitTarget.TakeDamageAuthoritative(dmg, ownerSlot);
            }
        }

        private void UpdateAttackBuilding()
        {
            if (_attackBuildingTarget == null)
            {
                return;
            }
            float dist = Vector3.Distance(transform.position, _attackBuildingTarget.transform.position);
            if (dist > attackRange + 1.5f)
            {
                MoveToward(_attackBuildingTarget.transform.position, attackRange + 1.0f);
                return;
            }
            if (_attackTimer <= 0f)
            {
                _attackTimer = attackCooldown;
                _attackBuildingTarget.TakeDamageAuthoritative(damage, ownerSlot);
            }
        }

        public void TakeDamageAuthoritative(float amount, int attackerSlot)
        {
            if (_isDead || !IsAuthoritativeHere) return;

            currentHp = Mathf.Max(0f, currentHp - amount);
            if (PhotonNetwork.IsConnected && photonView != null)
            {
                photonView.RPC(nameof(RpcSyncUnitHp), RpcTarget.All, currentHp);
            }

            RTSGameManager.Instance?.RecordSafeEvent(ownerSlot, "UNDER_ATTACK", RTSDefinitions.ClassifyZone(transform.position));

            if (currentHp <= 0f)
            {
                _isDead = true;
                if (PhotonNetwork.IsConnected && photonView != null)
                    PhotonNetwork.Destroy(gameObject);
                else
                    Destroy(gameObject);
            }
        }

        [PunRPC]
        private void RpcSyncUnitHp(float hp)
        {
            currentHp = hp;
        }

        public void OnPhotonSerializeView(PhotonStream stream, PhotonMessageInfo info)
        {
            if (stream.IsWriting)
            {
                stream.SendNext(transform.position);
                stream.SendNext(currentHp);
                stream.SendNext(ownerSlot);
            }
            else
            {
                _networkPos = (Vector3)stream.ReceiveNext();
                currentHp = (float)stream.ReceiveNext();
                ownerSlot = (int)stream.ReceiveNext();
            }
        }
    }
}
