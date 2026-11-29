using System.Collections.Generic;
using UnityEngine;

namespace BusSim
{
    /// <summary>
    /// One bus halt on the route: identity, its boarding point on the platform and
    /// the little passenger figures that wait there.
    /// </summary>
    public sealed class StationStop : MonoBehaviour
    {
        public int Index;
        public string StationName = "Halte";
        public float DistanceFromPrevM;
        public Vector3 BoardingPoint;

        private List<GameObject> mDots = new List<GameObject>();

        public void RegisterDot(GameObject dot)
        {
            if (dot == null) return;
            mDots.Add(dot);
        }

        public void SetWaitingVisual(int count)
        {
            for (int i = 0; i < mDots.Count; i++)
            {
                if (mDots[i] != null) mDots[i].SetActive(i < count);
            }
        }
    }
}
