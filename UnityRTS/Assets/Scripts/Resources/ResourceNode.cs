using CSE377.RTS.Core;
using UnityEngine;

namespace CSE377.RTS.Resources
{
    public class ResourceNode : MonoBehaviour
    {
        public ResourceType resourceType = ResourceType.Wood;
        public int remainingAmount = 800;

        public int Harvest(int requested)
        {
            if (remainingAmount <= 0) return 0;
            int taken = Mathf.Min(requested, remainingAmount);
            remainingAmount -= taken;

            float ratio = Mathf.Clamp(remainingAmount / 800f, 0.35f, 1f);
            transform.localScale = Vector3.one * ratio;

            if (remainingAmount <= 0)
            {
                gameObject.SetActive(false);
            }
            return taken;
        }
    }
}
