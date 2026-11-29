using UnityEngine;

namespace BusSim
{
    /// <summary>
    /// Top-level game state and glue: samples input first, runs pause, depot
    /// refueling, day completion and save/load. All gameplay systems talk
    /// through this singleton (assigned by Bootstrap).
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class GameManager : MonoBehaviour
    {
        public static GameManager Instance { get; private set; }

        public GameConfig Config;
        public InputReader Input;
        public BusController Bus;
        public RouteManager Route;
        public PassengerEconomy Economy;
        public FuelSystem Fuel;
        public DayNightCycle DayNight;
        public HUDController HUD;
        public TrackData Track;

        public int Day { get; private set; } = 1;
        public bool Paused { get; private set; }

        private bool mRefueling;
        private bool mRefuelDoneToast;

        public void Init(GameConfig cfg, InputReader input, BusController bus, RouteManager route,
                         PassengerEconomy economy, FuelSystem fuel, DayNightCycle dayNight,
                         HUDController hud, TrackData track)
        {
            Config = cfg;
            Input = input;
            Bus = bus;
            Route = route;
            Economy = economy;
            Fuel = fuel;
            DayNight = dayNight;
            HUD = hud;
            Track = track;
            Instance = this;
            LoadState();
        }

        private void Update()
        {
            if (Input == null || Bus == null) return;
            Input.Sample();

            if (Input.ConsumePauseMenu()) TogglePause();
            if (Input.ConsumeResetBus())
            {
                Bus.ResetBus(Track.DepotPos, Track.DepotRot);
                Route.RestartFrom(0);
                Toast(Loc.Get("toast.reset"));
            }
            if (Input.ConsumeToggleHints()) HUD.SetHintsVisible(!HUD.HintsVisible);

            if (Paused) return;

            Fuel.Tick(Time.deltaTime, Bus.CurrentThrottle, Mathf.Clamp01(Bus.SpeedKmh / Config.maxSpeedKmh));

            // Depot refuel: stand still near the pump and the tank fills up.
            float depotDist = Vector3.Distance(Bus.transform.position, Track.DepotPos);
            bool atPump = depotDist < 11f && Bus.SpeedKmh < 2f && !Fuel.Full;
            if (atPump && Economy.MoneyRp >= (long)Config.fuelPricePerLiterRp)
            {
                float liters = Fuel.Pump(Time.deltaTime, Economy.MoneyRp);
                long cost = (long)System.Math.Floor((double)liters * (double)Config.fuelPricePerLiterRp);
                Economy.ChargeFuel(cost);
                if (!mRefueling)
                {
                    mRefueling = true;
                    mRefuelDoneToast = false;
                    Toast(Loc.Get("toast.refueling"));
                }
            }
            else if (mRefueling)
            {
                mRefueling = false;
                if (!mRefuelDoneToast && Fuel.Full)
                {
                    mRefuelDoneToast = true;
                    Toast(Loc.Get("toast.refueled", Fmt.Rupiah(Economy.MoneyRp)));
                }
            }
            else if (atPump && Economy.MoneyRp < (long)Config.fuelPricePerLiterRp)
            {
                Toast(Loc.Get("toast.noMoneyFuel"));
            }
        }

        public void Toast(string message)
        {
            if (HUD != null) HUD.ShowToast(message);
        }

        public void SetPrompt(string message)
        {
            if (HUD != null) HUD.SetPrompt(message);
        }

        public void FareDing()
        {
            if (Bus != null) Bus.FareDing();
        }

        public void TogglePause()
        {
            Paused = !Paused;
            Time.timeScale = Paused ? 0f : 1f;
            if (HUD != null) HUD.ShowPause(Paused);
        }

        public void Resume()
        {
            if (Paused) TogglePause();
        }

        public void RestartRoute()
        {
            Resume();
            Bus.ResetBus(Track.DepotPos, Track.DepotRot);
            Route.RestartFrom(0);
            Toast(Loc.Get("toast.reset"));
        }

        public void CompleteDay()
        {
            Toast(Loc.Get("toast.dayDone", Day, Fmt.Rupiah(Economy.DayIncomeRp), Fmt.Rupiah(Economy.DayFuelCostRp)));
            Day++;
            Economy.RollDay();
            SaveProgress();
        }

        public void SaveProgress()
        {
            SaveSystem.Save(new GameSave
            {
                moneyRp = Economy.MoneyRp,
                day = Day,
                fuelLiters = Fuel.Liters,
                onboard = Economy.Onboard,
                stationIndex = Route.CurrentIndex,
                timeOfDay = DayNight.Hour,
            });
        }

        private void LoadState()
        {
            GameSave save = SaveSystem.Load();
            if (save == null)
            {
                Toast(Loc.Get("welcome.1"));
                Toast(Loc.Get("welcome.2"));
                return;
            }
            Day = Mathf.Max(1, save.day);
            Economy.SetState(save.moneyRp, save.onboard);
            Fuel.SetLiters(save.fuelLiters);
            Route.RestartFrom(save.stationIndex);
            DayNight.SetHour(save.timeOfDay);
            Toast(Loc.Get("toast.saved"));
        }
    }
}
