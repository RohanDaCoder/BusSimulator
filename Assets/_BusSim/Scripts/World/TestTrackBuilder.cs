using System.Collections.Generic;
using UnityEngine;

namespace BusSim
{
    /// <summary>Everything the gameplay systems need from the generated world.</summary>
    public sealed class TrackData
    {
        public List<StationStop> Stations = new List<StationStop>();
        public Vector3 DepotPos;
        public Quaternion DepotRot;
        public float LoopLength;
    }

    /// <summary>
    /// Procedural test world: a ~1.4 km rounded-rectangle ring road with lane
    /// dashes, 8 halts (platform, shelter, sign, waiting passengers), a depot with
    /// a fuel pump, trees and buildings. Indonesian left-hand traffic: halts sit
    /// on the left of the driving direction and the bus doors are on the left.
    /// Swap this world for extracted original maps later (docs/ROADMAP.md, M3).
    /// </summary>
    public static class TestTrackBuilder
    {
        private static readonly string[] StationNames =
        {
            "Terminal Kencana", "Halte Pasar Baru", "Halte Stasiun Kota", "Halte Pelabuhan Lama",
            "Halte Universitas", "Halte Bukit Asri", "Halte Masjid Agung", "Halte Pantai Ceria",
            "Halte Stadion", "Halte Pabrik Gula", "Halte Kota Tua", "Halte Pasar Malam",
            "Halte Persimpangan", "Halte Sawah Hijau", "Halte Bukit Cemara", "Halte Terminal Timur",
        };

        public static TrackData Build(GameConfig cfg, System.Random rng)
        {
            TrackData data = new TrackData();
            List<Vector3> path = BuildPath(cfg);
            int n = path.Count;
            data.LoopLength = PathLength(path);

            Material grass = BusVisual.Mat("Grass");
            Material road = BusVisual.Mat("Road");
            Material line = BusVisual.Mat("RoadLine");

            // ground plane (primitive is 10x10 units at scale 1)
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.position = new Vector3(0f, -0.02f, 0f);
            ground.transform.localScale = new Vector3(160f, 1f, 160f);
            ground.GetComponent<MeshRenderer>().sharedMaterial = grass;

            BuildRoadMesh(path, cfg.roadHalfWidth, road);
            BuildDashes(path, line);

            // stations, evenly spread but shifted away from the depot start
            int count = Mathf.Clamp(cfg.stationCount, 4, 16);
            float[] cum = Cumulative(path);
            int[] stationIndices = new int[count];
            for (int i = 0; i < count; i++)
            {
                int pi = (i * n / count + 8) % n;
                stationIndices[i] = pi;
                Vector3 p = path[pi];
                Vector3 dir = DirAt(path, pi);
                StationStop stop = BuildStation(i, p, dir, cfg, rng);
                data.Stations.Add(stop);
            }
            for (int i = 0; i < count; i++)
            {
                int prev = stationIndices[(i + count - 1) % count];
                int cur = stationIndices[i];
                float dist = cum[cur] - cum[prev];
                if (i == 0) dist = data.LoopLength - cum[prev] + cum[cur];
                data.Stations[i].DistanceFromPrevM = dist;
            }

            BuildDepot(path[0], DirAt(path, 0), cfg, out Vector3 depotPos, out Quaternion depotRot);
            data.DepotPos = depotPos;
            data.DepotRot = depotRot;

            BuildTrees(path, cfg, rng);
            BuildBuildings(path, cfg, rng, n);
            return data;
        }

        // ---- path ----------------------------------------------------------------

        private static List<Vector3> BuildPath(GameConfig cfg)
        {
            float a = cfg.trackHalfLengthX;
            float b = cfg.trackHalfWidthZ;
            float r = cfg.trackCornerRadius;
            float y = 0.06f;
            List<Vector3> pts = new List<Vector3>(128);

            AddStraight(pts, new Vector3(-(a - r), y, -b), new Vector3(a - r, y, -b));
            AddArc(pts, new Vector2(a - r, -(b - r)), r, -90f, 0f);
            AddStraight(pts, new Vector3(a, y, -(b - r)), new Vector3(a, y, b - r));
            AddArc(pts, new Vector2(a - r, b - r), r, 0f, 90f);
            AddStraight(pts, new Vector3(a - r, y, b), new Vector3(-(a - r), y, b));
            AddArc(pts, new Vector2(-(a - r), b - r), r, 90f, 180f);
            AddStraight(pts, new Vector3(-a, y, b - r), new Vector3(-a, y, -(b - r)));
            AddArc(pts, new Vector2(-(a - r), -(b - r)), r, 180f, 270f);
            return pts;
        }

        private static void AddPoint(List<Vector3> pts, Vector3 p)
        {
            if (pts.Count > 0 && (pts[pts.Count - 1] - p).sqrMagnitude < 0.0001f) return;
            pts.Add(p);
        }

        private static void AddStraight(List<Vector3> pts, Vector3 from, Vector3 to)
        {
            Vector3 delta = to - from;
            float len = delta.magnitude;
            int steps = Mathf.Max(1, Mathf.RoundToInt(len / 12f));
            for (int k = 0; k < steps; k++)
            {
                AddPoint(pts, from + delta * (k / (float)steps));
            }
        }

        private static void AddArc(List<Vector3> pts, Vector2 center, float radius, float fromDeg, float toDeg)
        {
            int steps = 12;
            for (int k = 0; k <= steps; k++)
            {
                float ang = Mathf.Deg2Rad * Mathf.Lerp(fromDeg, toDeg, k / (float)steps);
                AddPoint(pts, new Vector3(center.x + radius * Mathf.Cos(ang), 0.06f, center.y + radius * Mathf.Sin(ang)));
            }
        }

        private static Vector3 DirAt(List<Vector3> path, int i)
        {
            int n = path.Count;
            return (path[(i + 1) % n] - path[(i - 1 + n) % n]).normalized;
        }

        private static float PathLength(List<Vector3> path)
        {
            float sum = 0f;
            for (int i = 0; i < path.Count; i++)
                sum += Vector3.Distance(path[i], path[(i + 1) % path.Count]);
            return sum;
        }

        private static float[] Cumulative(List<Vector3> path)
        {
            float[] cum = new float[path.Count];
            for (int i = 1; i < path.Count; i++)
                cum[i] = cum[i - 1] + Vector3.Distance(path[i - 1], path[i]);
            return cum;
        }

        // ---- road ----------------------------------------------------------------

        private static void BuildRoadMesh(List<Vector3> path, float halfWidth, Material road)
        {
            int n = path.Count;
            Vector3[] verts = new Vector3[n * 2];
            Vector2[] uv = new Vector2[n * 2];
            int[] tris = new int[n * 6];

            for (int i = 0; i < n; i++)
            {
                Vector3 cur = path[i];
                Vector3 dir = DirAt(path, i);
                Vector3 left = Vector3.Cross(dir, Vector3.up).normalized;
                verts[i * 2] = cur + left * halfWidth;
                verts[i * 2 + 1] = cur - left * halfWidth;
                uv[i * 2] = new Vector2(0f, i);
                uv[i * 2 + 1] = new Vector2(1f, i);

                int li = i * 2;
                int ri = i * 2 + 1;
                int ln = ((i + 1) % n) * 2;
                int rn = ((i + 1) % n) * 2 + 1;
                tris[i * 6 + 0] = li; tris[i * 6 + 1] = rn; tris[i * 6 + 2] = ri;
                tris[i * 6 + 3] = li; tris[i * 6 + 4] = ln; tris[i * 6 + 5] = rn;
            }

            Mesh mesh = new Mesh();
            mesh.name = "RoadMesh";
            mesh.vertices = verts;
            mesh.uv = uv;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            GameObject go = new GameObject("Road");
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = road;
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
        }

        private static void BuildDashes(List<Vector3> path, Material line)
        {
            for (int i = 0; i < path.Count; i++)
            {
                GameObject dash = GameObject.CreatePrimitive(PrimitiveType.Cube);
                dash.name = "Dash" + i;
                UnityEngine.Object.Destroy(dash.GetComponent<Collider>());
                dash.transform.position = path[i] + Vector3.up * 0.075f;
                dash.transform.rotation = Quaternion.LookRotation(DirAt(path, i));
                dash.transform.localScale = new Vector3(0.22f, 0.02f, 3f);
                dash.GetComponent<MeshRenderer>().sharedMaterial = line;
            }
        }

        // ---- stations --------------------------------------------------------------

        private static StationStop BuildStation(int index, Vector3 p, Vector3 dir, GameConfig cfg, System.Random rng)
        {
            Vector3 left = Vector3.Cross(dir, Vector3.up).normalized;
            Material concrete = BusVisual.Mat("Concrete");
            Material shelter = BusVisual.Mat("Shelter");
            Material steel = BusVisual.Mat("Steel");
            Material sign = BusVisual.Mat("Sign");
            Material passenger = BusVisual.Mat("Passenger");

            GameObject go = new GameObject("Station" + index + "_" + StationNames[index % StationNames.Length]);
            go.transform.position = p;
            go.transform.rotation = Quaternion.LookRotation(dir);

            StationStop stop = go.AddComponent<StationStop>();
            stop.Index = index;
            stop.StationName = StationNames[index % StationNames.Length];

            // platform (keep the collider: it is a curb)
            GameObject platform = GameObject.CreatePrimitive(PrimitiveType.Cube);
            platform.name = "Platform";
            platform.transform.SetParent(go.transform, false);
            platform.transform.localPosition = left * (cfg.roadHalfWidth + 1.45f) + Vector3.up * 0.14f;
            platform.transform.localScale = new Vector3(2.8f, 0.28f, 16f);
            platform.GetComponent<MeshRenderer>().sharedMaterial = concrete;

            // shelter
            Vector3 shelterBase = left * (cfg.roadHalfWidth + 1.7f);
            Box(go, "ShelterRoof", shelterBase + Vector3.up * 2.62f, new Vector3(1.9f, 0.09f, 12.5f), shelter, false);
            for (int k = 0; k < 3; k++)
            {
                Box(go, "Post" + k, shelterBase + new Vector3(-0.7f, 1.3f, -5.4f + k * 5.4f),
                    new Vector3(0.14f, 2.6f, 0.14f), steel, false);
            }
            Box(go, "Bench", left * (cfg.roadHalfWidth + 2.1f) + Vector3.up * 0.5f,
                new Vector3(0.45f, 0.42f, 11f), concrete, false);

            // sign pole + board
            Cyl(go, "SignPole", left * (cfg.roadHalfWidth + 0.9f) + new Vector3(0f, 1.1f, 8.7f),
                new Vector3(0.14f, 1.1f, 0.14f), steel, false);
            Box(go, "SignBoard", left * (cfg.roadHalfWidth + 0.9f) + new Vector3(0f, 2.25f, 8.7f),
                new Vector3(0.06f, 0.5f, 1.1f), sign, false);
            AddNameText(go, stop.StationName, left * (cfg.roadHalfWidth + 1.6f) + Vector3.up * 3.15f);

            // waiting passenger figures (visible count follows the economy)
            for (int k = 0; k < 14; k++)
            {
                GameObject dot = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                dot.name = "Passenger" + k;
                UnityEngine.Object.Destroy(dot.GetComponent<Collider>());
                dot.transform.SetParent(go.transform, false);
                dot.transform.localPosition = left * (cfg.roadHalfWidth + 1.2f + (k % 3) * 0.65f)
                    + new Vector3(0f, 1.02f, -5.6f + (k / 3) * 1.35f);
                float s = 0.9f + (float)rng.NextDouble() * 0.25f;
                dot.transform.localScale = new Vector3(0.42f * s, 0.72f * s, 0.42f * s);
                dot.GetComponent<MeshRenderer>().sharedMaterial = passenger;
                stop.RegisterDot(dot);
            }

            stop.BoardingPoint = go.transform.TransformPoint(left * (cfg.roadHalfWidth + 1.45f));
            return stop;
        }

        private static void AddNameText(GameObject parent, string stationName, Vector3 localPos)
        {
            Font font = UiFonts.Default();
            if (font == null) return;
            GameObject go = new GameObject("StationName");
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
            TextMesh tm = go.AddComponent<TextMesh>();
            tm.text = stationName;
            tm.font = font;
            tm.fontSize = 30;
            tm.characterSize = 0.055f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = new Color(1f, 0.92f, 0.55f);
            go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
        }

        // ---- depot ------------------------------------------------------------------

        private static void BuildDepot(Vector3 p, Vector3 dir, GameConfig cfg, out Vector3 depotPos, out Quaternion depotRot)
        {
            Vector3 left = Vector3.Cross(dir, Vector3.up).normalized;
            Vector3 right = -left;
            Material depot = BusVisual.Mat("Depot");
            Material steel = BusVisual.Mat("Steel");
            Material fuelSign = BusVisual.Mat("FuelSign");

            GameObject go = new GameObject("Depot");
            go.transform.position = p;
            go.transform.rotation = Quaternion.LookRotation(dir);

            Box(go, "DepotHall", right * (cfg.roadHalfWidth + 10.5f) + Vector3.up * 2.7f,
                new Vector3(18f, 5.4f, 10f), depot, true);
            Box(go, "DepotRoof", right * (cfg.roadHalfWidth + 10.5f) + Vector3.up * 5.6f,
                new Vector3(19f, 0.3f, 11f), depot, false);
            Box(go, "FuelPump", right * (cfg.roadHalfWidth + 2.3f) + Vector3.up * 0.62f,
                new Vector3(0.55f, 1.05f, 0.4f), steel, false);
            Box(go, "FuelSign", right * (cfg.roadHalfWidth + 2.3f) + Vector3.up * 2.3f,
                new Vector3(1.15f, 0.55f, 0.08f), fuelSign, false);

            depotPos = p + Vector3.up * 0.32f;
            depotRot = Quaternion.LookRotation(dir);
        }

        // ---- decoration ----------------------------------------------------------------

        private static void BuildTrees(List<Vector3> path, GameConfig cfg, System.Random rng)
        {
            Material trunk = BusVisual.Mat("Trunk");
            Material foliage = BusVisual.Mat("Foliage");
            for (int i = 0; i < path.Count; i += 2)
            {
                Vector3 dir = DirAt(path, i);
                Vector3 left = Vector3.Cross(dir, Vector3.up).normalized;
                float off = cfg.roadHalfWidth + 4.5f + (float)rng.NextDouble() * 13f;
                Vector3 basePos = path[i] - left * off;

                GameObject tree = new GameObject("Tree" + i);
                tree.transform.position = basePos;

                GameObject t = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                t.name = "Trunk";
                t.transform.SetParent(tree.transform, false);
                t.transform.localPosition = new Vector3(0f, 1.35f, 0f);
                t.transform.localScale = new Vector3(0.34f, 1.35f, 0.34f);
                t.GetComponent<MeshRenderer>().sharedMaterial = trunk;

                GameObject f = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                f.name = "Foliage";
                UnityEngine.Object.Destroy(f.GetComponent<Collider>());
                f.transform.SetParent(tree.transform, false);
                float s = 0.85f + (float)rng.NextDouble() * 0.5f;
                f.transform.localPosition = new Vector3(0f, 3.3f, 0f);
                f.transform.localScale = new Vector3(3.1f * s, 2.6f * s, 3.1f * s);
                f.GetComponent<MeshRenderer>().sharedMaterial = foliage;
            }
        }

        private static void BuildBuildings(List<Vector3> path, GameConfig cfg, System.Random rng, int n)
        {
            Material a = BusVisual.Mat("Building");
            Material b = BusVisual.Mat("BuildingAlt");
            for (int k = 0; k < 18; k++)
            {
                int i = rng.Next(n);
                Vector3 dir = DirAt(path, i);
                Vector3 left = Vector3.Cross(dir, Vector3.up).normalized;
                float off = cfg.roadHalfWidth + 17f + (float)rng.NextDouble() * 26f;
                Vector3 basePos = path[i] - left * off;

                GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = "Building" + k;
                go.transform.position = basePos + Vector3.up * 0f;
                go.transform.rotation = Quaternion.LookRotation(dir);
                float w = 8f + (float)rng.NextDouble() * 9f;
                float h = 6f + (float)rng.NextDouble() * 21f;
                float d = 8f + (float)rng.NextDouble() * 9f;
                go.transform.localScale = new Vector3(w, h, d);
                go.transform.position += Vector3.up * (h * 0.5f);
                go.GetComponent<MeshRenderer>().sharedMaterial = (k % 2 == 0) ? a : b;
            }
        }

        // ---- primitives -------------------------------------------------------------

        private static GameObject Box(GameObject parent, string name, Vector3 localPos, Vector3 size, Material mat, bool keepCollider)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            if (!keepCollider) UnityEngine.Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = size;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }

        private static GameObject Cyl(GameObject parent, string name, Vector3 localPos, Vector3 scale, Material mat, bool keepCollider)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = name;
            if (!keepCollider) UnityEngine.Object.Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent.transform, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }
    }
}
