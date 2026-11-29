using System.Collections.Generic;
using UnityEngine;

namespace BusSim
{
    public enum RouteState { ToStation, DoorsCycle, Boarding, Departing }

    /// <summary>
    /// Drives the service loop: drive to the next halt, stop, open the doors,
    /// let passengers alight and board (fares are paid while boarding), close the
    /// doors and depart. A completed loop ends the day with a summary and a save.
    /// </summary>
    public sealed class RouteManager : MonoBehaviour
    {
        private BusController mBus;
        private PassengerEconomy mEconomy;
        private List<StationStop> mStations;
        private Transform mBeacon;
        private System.Random mRng;

        public RouteState State { get; private set; }
        public int CurrentIndex { get; private set; }

        private float mTimer;
        private int mToBoard;
        private int mBoardedCount;
        private long mBoardFareTotal;

        public StationStop Current { get { return mStations[CurrentIndex]; } }
        public int StationCount { get { return mStations.Count; } }

        public float DistanceToNextM
        {
            get { return Vector3.Distance(mBus.transform.position, Current.BoardingPoint); }
        }

        public float EtaSeconds
        {
            get { return DistanceToNextM / Mathf.Max(mBus.SpeedMs, 4f); }
        }

        public void Init(BusController bus, PassengerEconomy economy, List<StationStop> stations,
                         Transform beacon, int seed)
        {
            mBus = bus;
            mEconomy = economy;
            mStations = stations;
            mBeacon = beacon;
            mRng = new System.Random(seed);
            CurrentIndex = 0;
            State = RouteState.ToStation;
            for (int i = 0; i < mStations.Count; i++)
            {
                mStations[i].SetWaitingVisual(mEconomy.Waiting[i]);
            }
        }

        public void RestartFrom(int index)
        {
            CurrentIndex = Mathf.Clamp(index, 0, mStations.Count - 1);
            State = RouteState.ToStation;
            mBus.CloseDoors();
        }

        private void Update()
        {
            if (mBus == null || GameManager.Instance == null) return;
            switch (State)
            {
                case RouteState.ToStation: UpdateToStation(); break;
                case RouteState.DoorsCycle: UpdateDoorsCycle(); break;
                case RouteState.Boarding: UpdateBoarding(); break;
                case RouteState.Departing: UpdateDeparting(); break;
            }
            UpdateBeacon();
        }

        private void UpdateToStation()
        {
            float dist = DistanceToNextM;
            if (dist < 15f && mBus.SpeedKmh < 2.5f)
            {
                State = RouteState.DoorsCycle;
                mTimer = 0f;
                Mgr().SetPrompt(Loc.Get("prompt.openDoors"));
                Mgr().Toast(Loc.Get("toast.arrived", Current.StationName));
            }
            else
            {
                Mgr().SetPrompt(null);
            }
        }

        private void UpdateDoorsCycle()
        {
            // Player left again without boarding - resume the hunt.
            if (mBus.SpeedKmh > 6f)
            {
                State = RouteState.ToStation;
                Mgr().SetPrompt(null);
                return;
            }
            mTimer += Time.deltaTime;
            if (mTimer > 2f && !mBus.DoorsOpen) mBus.ToggleDoors();
            if (mBus.DoorsOpen) BeginBoarding();
        }

        private void BeginBoarding()
        {
            State = RouteState.Boarding;
            mTimer = 0.6f;
            int alight = mEconomy.TakeAlighting(mRng);
            if (alight > 0)
            {
                mEconomy.Alight(alight);
                Mgr().Toast(Loc.Get("toast.alighted", alight));
            }
            mToBoard = mEconomy.Waiting[CurrentIndex];
            mBoardedCount = 0;
            mBoardFareTotal = 0;
        }

        private void UpdateBoarding()
        {
            mTimer -= Time.deltaTime;
            if (mTimer > 0f) return;

            if (mToBoard > 0)
            {
                int fare;
                if (mEconomy.TryBoard(Current.DistanceFromPrevM / 1000f, out fare))
                {
                    mToBoard--;
                    mBoardedCount++;
                    mBoardFareTotal += fare;
                    mEconomy.Waiting[CurrentIndex] = mToBoard;
                    Current.SetWaitingVisual(mToBoard);
                    Mgr().FareDing();
                    mTimer = 0.35f;
                    return;
                }
                Mgr().Toast(Loc.Get("toast.full"));
            }

            if (mBoardedCount > 0)
            {
                Mgr().Toast(Loc.Get("toast.boarded", mBoardedCount, Fmt.Rupiah(mBoardFareTotal)));
            }
            State = RouteState.Departing;
            Mgr().SetPrompt(Loc.Get("prompt.closeDoors"));
        }

        private void UpdateDeparting()
        {
            if (mBus.SpeedKmh > 4f && !mBus.DoorsOpen)
            {
                Advance();
                Mgr().SetPrompt(null);
            }
        }

        private void Advance()
        {
            CurrentIndex = (CurrentIndex + 1) % mStations.Count;
            State = RouteState.ToStation;
            if (CurrentIndex == 0) Mgr().CompleteDay();
            Mgr().SaveProgress();
        }

        private void UpdateBeacon()
        {
            if (mBeacon == null) return;
            mBeacon.position = Current.BoardingPoint + Vector3.up * 3.4f;
            float pulse = 1f + Mathf.Sin(Time.time * 3.2f) * 0.12f;
            mBeacon.localScale = new Vector3(pulse, 1f, pulse);
        }

        private GameManager Mgr()
        {
            return GameManager.Instance;
        }
    }
}
