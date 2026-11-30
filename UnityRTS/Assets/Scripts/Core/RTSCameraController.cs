using UnityEngine;
using UnityEngine.InputSystem;

namespace CSE377.RTS.Core
{
    public class RTSCameraController : MonoBehaviour
    {
        public float panSpeed = 24f;
        public float zoomSpeed = 0.04f;
        public float minY = 10f;
        public float maxY = 42f;
        public float mapLimit = 32f;

        private void Update()
        {
            var kb = Keyboard.current;
            var mouse = Mouse.current;

            Vector3 move = Vector3.zero;
            if (kb != null && GUIUtility.keyboardControl == 0)
            {
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) move.z += 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) move.z -= 1f;
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) move.x -= 1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) move.x += 1f;
            }

            Vector3 pos = transform.position + move.normalized * (panSpeed * Time.deltaTime);

            if (mouse != null)
            {
                float scroll = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f)
                {
                    pos.y -= scroll * zoomSpeed;
                }
            }

            pos.x = Mathf.Clamp(pos.x, -mapLimit, mapLimit);
            pos.z = Mathf.Clamp(pos.z, -mapLimit - 14f, mapLimit);
            pos.y = Mathf.Clamp(pos.y, minY, maxY);
            transform.position = pos;
        }
    }
}
