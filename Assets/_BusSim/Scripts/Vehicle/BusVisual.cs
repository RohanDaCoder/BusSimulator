using UnityEngine;

namespace BusSim
{
    /// <summary>
    /// Procedural low-poly 11 m city bus: left-hand doors (Indonesian left-hand
    /// traffic), red-white livery, working lights and sliding doors. Built at
    /// runtime from primitives so the project builds with zero art assets;
    /// docs/ASSET_EXTRACTION.md explains how to swap in the original game's
    /// bus models later.
    /// </summary>
    public sealed class BusVisual
    {
        private Transform[] mWheels = new Transform[6];
        private Transform mDoorFront, mDoorMidA, mDoorMidB;
        private Vector3 mDoorFrontBase, mDoorMidABase, mDoorMidBBase;
        private Light[] mHeadlights = new Light[2];
        private Material mHeadlightMat, mTailMat, mBlinkerLMat, mBlinkerRMat;
        private Transform mDriverEye;

        public Transform DriverEye { get { return mDriverEye; } }

        public static BusVisual Build(GameObject busRoot)
        {
            BusVisual v = new BusVisual();
            Transform root = busRoot.transform;

            Material body = Mat("BusBody");
            Material accent = Mat("BusAccent");
            Material glass = Mat("GlassDark");
            Material rubber = Mat("WheelRubber");
            Material steel = Mat("Steel");
            Material signMat = Mat("Sign");
            Material interior = Mat("InteriorLight");
            v.mHeadlightMat = Mat("BusLightFront");
            v.mTailMat = Mat("BusLightRear");
            v.mBlinkerLMat = Mat("Blinker");
            v.mBlinkerRMat = Mat("Blinker");

            // body
            Box("Body", root, new Vector3(0f, 2.05f, 0.25f), new Vector3(2.35f, 2.05f, 11.0f), body);
            Box("Skirt", root, new Vector3(0f, 1.05f, 0.25f), new Vector3(2.36f, 0.45f, 11.05f), rubber);
            Box("Roof", root, new Vector3(0f, 3.12f, 0.25f), new Vector3(2.15f, 0.14f, 10.6f), body);
            Box("ACPod", root, new Vector3(0.25f, 3.27f, -0.6f), new Vector3(1.5f, 0.18f, 3.2f), steel);
            Box("Stripe", root, new Vector3(0f, 1.62f, 0.25f), new Vector3(2.42f, 0.34f, 11.02f), accent);

            // front / rear
            Box("Windshield", root, new Vector3(0f, 2.62f, 5.51f), new Vector3(2.1f, 1.15f, 0.08f), glass);
            Box("Grille", root, new Vector3(0f, 1.45f, 5.51f), new Vector3(1.9f, 0.55f, 0.08f), rubber);
            Box("FrontBumper", root, new Vector3(0f, 0.85f, 5.62f), new Vector3(2.5f, 0.5f, 0.22f), rubber);
            Box("DestSign", root, new Vector3(0f, 3.02f, 5.53f), new Vector3(1.7f, 0.3f, 0.1f), signMat);
            Box("RearBumper", root, new Vector3(0f, 0.85f, -5.62f), new Vector3(2.5f, 0.5f, 0.22f), rubber);
            Box("RearPanel", root, new Vector3(0f, 2.3f, -5.51f), new Vector3(2.15f, 1.6f, 0.08f), body);
            Box("Exhaust", root, new Vector3(0.85f, 0.6f, -5.6f), new Vector3(0.18f, 0.18f, 0.3f), steel);

            // side windows (door gap on the left)
            Box("WinFL", root, new Vector3(-1.18f, 2.66f, 3.6f), new Vector3(0.06f, 1.0f, 3.2f), glass);
            Box("WinFR", root, new Vector3(1.18f, 2.66f, 3.6f), new Vector3(0.06f, 1.0f, 3.2f), glass);
            Box("WinRL", root, new Vector3(-1.18f, 2.66f, -3.7f), new Vector3(0.06f, 1.0f, 3.4f), glass);
            Box("WinRR", root, new Vector3(1.18f, 2.66f, -3.7f), new Vector3(0.06f, 1.0f, 3.4f), glass);

            // mirrors
            Box("MirrorArmL", root, new Vector3(-1.32f, 2.98f, 5.05f), new Vector3(0.3f, 0.05f, 0.05f), steel);
            Box("MirrorL", root, new Vector3(-1.48f, 2.86f, 5.05f), new Vector3(0.05f, 0.3f, 0.2f), steel);
            Box("MirrorArmR", root, new Vector3(1.32f, 2.98f, 5.05f), new Vector3(0.3f, 0.05f, 0.05f), steel);
            Box("MirrorR", root, new Vector3(1.48f, 2.86f, 5.05f), new Vector3(0.05f, 0.3f, 0.2f), steel);

            // interior
            Box("Floor", root, new Vector3(0f, 1.08f, 0.2f), new Vector3(2.2f, 0.06f, 9.6f), rubber);
            Box("Dash", root, new Vector3(-0.7f, 1.5f, 4.6f), new Vector3(0.95f, 0.3f, 0.4f), rubber);
            Box("DriverSeat", root, new Vector3(-0.7f, 1.5f, 4.15f), new Vector3(0.55f, 0.55f, 0.55f), rubber);
            Box("CeilingLight", root, new Vector3(0f, 3.05f, 0.2f), new Vector3(1.4f, 0.03f, 9.0f), interior);
            GameObject wheel = Cyl("SteeringWheel", root, new Vector3(-0.7f, 1.85f, 4.55f),
                new Vector3(0.38f, 0.035f, 0.38f), rubber);
            wheel.transform.localRotation = Quaternion.Euler(65f, 0f, 0f);

            GameObject eye = new GameObject("DriverEye");
            eye.transform.SetParent(root, false);
            eye.transform.localPosition = new Vector3(-0.7f, 2.25f, 4.3f);
            eye.transform.localRotation = Quaternion.Euler(8f, 0f, 0f);
            v.mDriverEye = eye.transform;

            // doors (left side): single front door + double middle door
            GameObject doorFront = Box("DoorFront", root, new Vector3(-1.21f, 2.0f, 4.95f),
                new Vector3(0.07f, 1.95f, 1.1f), body);
            Box("DoorFrontGlass", doorFront.transform, new Vector3(-0.01f, 0.45f, 0f),
                new Vector3(0.07f, 0.85f, 0.95f), glass);
            GameObject doorMidA = Box("DoorMidA", root, new Vector3(-1.21f, 2.0f, -0.35f),
                new Vector3(0.07f, 1.95f, 0.92f), body);
            Box("DoorMidAGlass", doorMidA.transform, new Vector3(-0.01f, 0.45f, 0f),
                new Vector3(0.07f, 0.85f, 0.8f), glass);
            GameObject doorMidB = Box("DoorMidB", root, new Vector3(-1.21f, 2.0f, -1.3f),
                new Vector3(0.07f, 1.95f, 0.92f), body);
            Box("DoorMidBGlass", doorMidB.transform, new Vector3(-0.01f, 0.45f, 0f),
                new Vector3(0.07f, 0.85f, 0.8f), glass);
            v.mDoorFront = doorFront.transform;
            v.mDoorMidA = doorMidA.transform;
            v.mDoorMidB = doorMidB.transform;
            v.mDoorFrontBase = doorFront.transform.localPosition;
            v.mDoorMidABase = doorMidA.transform.localPosition;
            v.mDoorMidBBase = doorMidB.transform.localPosition;

            // lights
            for (int i = 0; i < 2; i++)
            {
                float side = (i == 0) ? -1f : 1f;
                GameObject hl = Box("Headlight" + i, root, new Vector3(side * 0.82f, 1.28f, 5.58f),
                    new Vector3(0.45f, 0.28f, 0.06f), v.mHeadlightMat);
                Light light = hl.AddComponent<Light>();
                light.type = LightType.Spot;
                light.spotAngle = 34f;
                light.range = 42f;
                light.intensity = 2.6f;
                light.color = new Color(1f, 0.95f, 0.82f);
                light.shadows = LightShadows.None;
                light.enabled = false;
                v.mHeadlights[i] = light;

                Box("TailLight" + i, root, new Vector3(side * 0.95f, 1.28f, -5.6f),
                    new Vector3(0.4f, 0.26f, 0.06f), v.mTailMat);
                Box("BlinkerF" + i, root, new Vector3(side * 1.05f, 1.28f, 5.58f),
                    new Vector3(0.22f, 0.2f, 0.06f), side < 0 ? v.mBlinkerLMat : v.mBlinkerRMat);
                Box("BlinkerR" + i, root, new Vector3(side * 1.05f, 1.28f, -5.6f),
                    new Vector3(0.22f, 0.2f, 0.06f), side < 0 ? v.mBlinkerLMat : v.mBlinkerRMat);
            }

            // wheels
            for (int i = 0; i < v.mWheels.Length; i++)
            {
                GameObject wheelRoot = new GameObject("WheelVisual" + i);
                wheelRoot.transform.SetParent(root, false);
                wheelRoot.transform.localPosition = BusLayout.Wheels[i];
                GameObject tire = Cyl("Tire", wheelRoot.transform, Vector3.zero,
                    new Vector3(1.04f, 0.165f, 1.04f), rubber);
                tire.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                GameObject hub = Cyl("Hub", wheelRoot.transform, Vector3.zero,
                    new Vector3(0.46f, 0.175f, 0.46f), steel);
                hub.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
                v.mWheels[i] = wheelRoot.transform;
            }
            return v;
        }

        public void SyncWheel(int index, Vector3 position, Quaternion rotation)
        {
            mWheels[index].SetPositionAndRotation(position, rotation);
        }

        public void UpdateDoors(float open01)
        {
            mDoorFront.localPosition = mDoorFrontBase + new Vector3(0f, 0f, 1.12f * open01);
            mDoorMidA.localPosition = mDoorMidABase + new Vector3(0f, 0f, 0.9f * open01);
            mDoorMidB.localPosition = mDoorMidBBase - new Vector3(0f, 0f, 0.9f * open01);
        }

        public void SetHeadlights(bool on)
        {
            for (int i = 0; i < mHeadlights.Length; i++) mHeadlights[i].enabled = on;
            mHeadlightMat.SetColor("_EmissionColor", on ? new Color(1.9f, 1.85f, 1.6f) : Color.black);
            mTailMat.SetColor("_EmissionColor", on ? new Color(1.2f, 0.12f, 0.08f) : new Color(0.1f, 0.02f, 0.02f));
        }

        public void SetBlinkers(bool left, bool right, bool on)
        {
            Color lit = new Color(2.2f, 1.0f, 0.12f);
            Color dim = new Color(0.25f, 0.12f, 0.02f);
            mBlinkerLMat.SetColor("_EmissionColor", left && on ? lit : dim);
            mBlinkerRMat.SetColor("_EmissionColor", right && on ? lit : dim);
        }

        private static GameObject Box(string name, Transform parent, Vector3 localPos, Vector3 size, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }

        private static GameObject Cyl(string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = name;
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }

        private static GameObject Sph(string name, Transform parent, Vector3 localPos, float radius, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = name;
            Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = new Vector3(radius * 2f, radius * 2f, radius * 2f);
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }

        /// <summary>Load a material from Resources/Materials and clone it for this bus.</summary>
        public static Material Mat(string name)
        {
            Material m = Resources.Load<Material>("Materials/" + name);
            if (m != null) return Object.Instantiate(m);
            Shader shader = Shader.Find("Standard");
            return new Material(shader);
        }
    }
}
