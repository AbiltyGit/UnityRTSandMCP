using System.Collections.Generic;
using CSE377.RTS.AI;
using CSE377.RTS.Buildings;
using CSE377.RTS.Core;
using CSE377.RTS.Resources;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CSE377.RTS.Units
{
    /// <summary>
    /// Handles single-click, box multi-selection, formation movement, worker gathering, and attack commands.
    /// </summary>
    public class RTSSelectionController : MonoBehaviour
    {
        public readonly List<RTSUnit> SelectedUnits = new List<RTSUnit>();

        private Vector2 _dragStart;
        private bool _isDragging;

        private void Update()
        {
            var mouse = Mouse.current;
            if (mouse == null || Camera.main == null) return;

            Vector2 mousePos = mouse.position.ReadValue();
            if (IsPointerOverHudOrAiPanel(mousePos)) return;

            if (mouse.leftButton.wasPressedThisFrame)
            {
                _dragStart = mousePos;
                _isDragging = true;
            }

            if (mouse.leftButton.wasReleasedThisFrame && _isDragging)
            {
                _isDragging = false;
                if (Vector2.Distance(_dragStart, mousePos) < 10f)
                {
                    SelectSingle(mousePos);
                }
                else
                {
                    SelectBox(_dragStart, mousePos);
                }
            }

            if (mouse.rightButton.wasPressedThisFrame && SelectedUnits.Count > 0)
            {
                IssueRightClickCommand(mousePos);
            }
        }

        private bool IsPointerOverHudOrAiPanel(Vector2 mousePos)
        {
            // Top bar (52px), bottom bar (95px), right AI panel when open (410px)
            if (mousePos.y > Screen.height - 56f || mousePos.y < 100f) return true;
            if (AiCommanderPanel.Instance != null && AiCommanderPanel.Instance.IsOpen && mousePos.x > Screen.width - 420f)
                return true;
            return false;
        }

        private void ClearSelection()
        {
            foreach (var u in SelectedUnits)
                if (u != null) u.SetSelected(false);
            SelectedUnits.Clear();
        }

        private void SelectSingle(Vector2 screenPos)
        {
            ClearSelection();
            Ray ray = Camera.main.ScreenPointToRay(screenPos);
            if (Physics.Raycast(ray, out RaycastHit hit, 200f))
            {
                var unit = hit.collider.GetComponentInParent<RTSUnit>();
                if (unit != null && unit.ownerSlot == RTSGameManager.Instance.LocalPlayerSlot)
                {
                    unit.SetSelected(true);
                    SelectedUnits.Add(unit);
                }
            }
        }

        private void SelectBox(Vector2 p1, Vector2 p2)
        {
            ClearSelection();
            Rect rect = new Rect(
                Mathf.Min(p1.x, p2.x),
                Mathf.Min(p1.y, p2.y),
                Mathf.Abs(p1.x - p2.x),
                Mathf.Abs(p1.y - p2.y));

            int localSlot = RTSGameManager.Instance.LocalPlayerSlot;
            foreach (var unit in RTSGameManager.Instance.AllUnits)
            {
                if (unit == null || unit.ownerSlot != localSlot) continue;
                Vector3 sp = Camera.main.WorldToScreenPoint(unit.transform.position);
                if (sp.z > 0 && rect.Contains(new Vector2(sp.x, sp.y)))
                {
                    unit.SetSelected(true);
                    SelectedUnits.Add(unit);
                }
            }
        }

        private void IssueRightClickCommand(Vector2 screenPos)
        {
            Ray ray = Camera.main.ScreenPointToRay(screenPos);
            if (!Physics.Raycast(ray, out RaycastHit hit, 200f)) return;

            int localSlot = RTSGameManager.Instance.LocalPlayerSlot;

            var enemyUnit = hit.collider.GetComponentInParent<RTSUnit>();
            if (enemyUnit != null && enemyUnit.ownerSlot != localSlot)
            {
                foreach (var u in SelectedUnits) u?.IssueAttackUnit(enemyUnit);
                return;
            }

            var enemyBuilding = hit.collider.GetComponentInParent<RTSBuilding>();
            if (enemyBuilding != null && enemyBuilding.ownerSlot != localSlot)
            {
                foreach (var u in SelectedUnits) u?.IssueAttackBuilding(enemyBuilding);
                return;
            }

            var resNode = hit.collider.GetComponentInParent<ResourceNode>();
            if (resNode != null)
            {
                foreach (var u in SelectedUnits)
                {
                    if (u != null && u.unitType == UnitType.Worker)
                        u.IssueGather(resNode);
                    else
                        u?.IssueMove(hit.point);
                }
                return;
            }

            // Formation movement on ground
            int cols = Mathf.CeilToInt(Mathf.Sqrt(SelectedUnits.Count));
            for (int i = 0; i < SelectedUnits.Count; i++)
            {
                if (SelectedUnits[i] == null) continue;
                int c = i % cols;
                int r = i / cols;
                Vector3 offset = new Vector3((c - (cols - 1) * 0.5f) * 2.0f, 0f, (r - 0.5f) * 2.0f);
                SelectedUnits[i].IssueMove(hit.point + offset);
            }
        }

        private void OnGUI()
        {
            if (!_isDragging || Mouse.current == null) return;
            Vector2 cur = Mouse.current.position.ReadValue();
            if (Vector2.Distance(_dragStart, cur) < 10f) return;

            float x = Mathf.Min(_dragStart.x, cur.x);
            float y = Screen.height - Mathf.Max(_dragStart.y, cur.y);
            float w = Mathf.Abs(_dragStart.x - cur.x);
            float h = Mathf.Abs(_dragStart.y - cur.y);
            GUI.Box(new Rect(x, y, w, h), "");
        }
    }
}
