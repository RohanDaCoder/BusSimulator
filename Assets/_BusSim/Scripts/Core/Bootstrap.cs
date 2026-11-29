using UnityEngine;

namespace BusSim
{
    /// <summary>
    /// Scene entry point: builds the whole game at runtime - world, bus, camera
    /// rig, day/night, route, HUD and systems - so the scene file stays tiny
    /// and the project needs no hand-authored assets.
    /// </summary>
    [DefaultExecutionOrder(-200)]
    public sealed class Bootstrap : MonoBehaviour
    {
        private const int Seed = 20261129;

        private void Awake()
        {
            GameConfig cfg = GameConfig.LoadOrDefault();
            cfg.Save(); // write the tuning file once so it can be edited
            Loc.Init(cfg.language);

            System.Random rng = new System.Random(Seed);
            TrackData track = TestTrackBuilder.Build(cfg, rng);
            InputReader input = new InputReader();
            FuelSystem fuel = new FuelSystem(cfg, cfg.fuelStartFraction);

            GameObject busGo = new GameObject("Bus");
            BusController bus = busGo.AddComponent<BusController>();
            bus.Init(cfg, input, fuel);
            busGo.transform.SetPositionAndRotation(track.DepotPos, track.DepotRot);

            Camera cam = Camera.main;
            if (cam == null)
            {
                GameObject camGo = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
                camGo.tag = "MainCamera";
                cam = camGo.GetComponent<Camera>();
            }
            ChaseCameraController camRig = cam.gameObject.AddComponent<ChaseCameraController>();
            camRig.Init(busGo.transform, bus, cam, input);

            DayNightCycle dayNight = new GameObject("DayNight").AddComponent<DayNightCycle>();
            dayNight.Init(cfg, bus, FindSun(), cam);

            PassengerEconomy economy = new PassengerEconomy(cfg, rng, track.Stations.Count);

            GameObject beacon = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            beacon.name = "NextStationBeacon";
            UnityEngine.Object.Destroy(beacon.GetComponent<Collider>());
            beacon.GetComponent<MeshRenderer>().sharedMaterial = BusVisual.Mat("BeaconGreen");
            beacon.transform.localScale = new Vector3(1.3f, 3.6f, 1.3f);

            RouteManager route = new GameObject("Route").AddComponent<RouteManager>();
            route.Init(bus, economy, track.Stations, beacon.transform, Seed + 1);

            HUDController hud = new GameObject("HUD").AddComponent<HUDController>();
            hud.Init(cfg, bus, route, economy, fuel, dayNight);

            new GameObject("GameManager").AddComponent<GameManager>()
                .Init(cfg, input, bus, route, economy, fuel, dayNight, hud, track);

            Time.fixedDeltaTime = 0.013f;
            Application.targetFrameRate = 120;
        }

        private static Light FindSun()
        {
            Light[] lights = UnityEngine.Object.FindObjectsOfType<Light>();
            for (int i = 0; i < lights.Length; i++)
            {
                if (lights[i].type == LightType.Directional) return lights[i];
            }
            GameObject go = new GameObject("Sun");
            Light sun = go.AddComponent<Light>();
            sun.type = LightType.Directional;
            return sun;
        }
    }
}
