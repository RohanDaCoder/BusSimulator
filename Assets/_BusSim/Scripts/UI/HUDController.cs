using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace BusSim
{
    /// <summary>Shared font lookup with graceful fallbacks (built-in + OS fonts).</summary>
    public static class UiFonts
    {
        private static Font sFont;

        public static Font Default()
        {
            if (sFont != null) return sFont;
            try
            {
                sFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            }
            catch (System.Exception)
            {
                sFont = null;
            }
            if (sFont == null)
            {
                try
                {
                    sFont = Font.CreateDynamicFontFromOSFont("Arial", 28);
                }
                catch (System.Exception)
                {
                    sFont = null;
                }
            }
            return sFont;
        }
    }

    /// <summary>
    /// In-game HUD and pause menu, built with uGUI at runtime so the project
    /// needs no hand-authored UI assets: money, day/clock, passengers, fuel,
    /// route info with next-stop direction, speed, gear, RPM bar, blinker
    /// arrows, toasts, contextual prompts and the pause menu.
    /// </summary>
    public sealed class HUDController : MonoBehaviour
    {
        private GameConfig mCfg;
        private BusController mBus;
        private RouteManager mRoute;
        private PassengerEconomy mEconomy;
        private FuelSystem mFuel;
        private DayNightCycle mDayNight;

        private Text mMoney, mDayClock, mPassengers, mFuelText;
        private Text mRouteTitle, mNext, mDistEta;
        private Text mSpeed, mGear, mDoorState, mPrompt, mMoneyTicker;
        private Image mFuelFill, mRpmFill, mBlinkerL, mBlinkerR;
        private GameObject mPauseOverlay;
        private RectTransform mHints;
        private readonly Text[] mToasts = new Text[3];
        private readonly string[] mToastMsgs = new string[3];
        private readonly float[] mToastTimes = new float[3];
        private float mTickerUntil;
        private bool mHintsVisible = true;

        public bool HintsVisible { get { return mHintsVisible; } }

        private static readonly string[] CompassKeys = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };

        public void Init(GameConfig cfg, BusController bus, RouteManager route,
                         PassengerEconomy economy, FuelSystem fuel, DayNightCycle dayNight)
        {
            mCfg = cfg;
            mBus = bus;
            mRoute = route;
            mEconomy = economy;
            mFuel = fuel;
            mDayNight = dayNight;
            mEconomy.PassengerBoarded += OnPassengerBoarded;
            BuildCanvas();
        }

        private void BuildCanvas()
        {
            GameObject canvasGo = new GameObject("Canvas", typeof(Canvas));
            Canvas canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            if (FindObjectOfType<EventSystem>() == null)
            {
                GameObject es = new GameObject("EventSystem", typeof(EventSystem));
                es.AddComponent<StandaloneInputModule>();
            }

            Transform root = canvasGo.transform;
            Color white = Color.white;
            Color amber = new Color(1f, 0.82f, 0.3f);
            Color soft = new Color(0.85f, 0.88f, 0.92f);

            // ---- top-left: money, day, passengers, fuel
            RectTransform info = Panel(root, "InfoPanel", new Vector2(0f, 1f), new Vector2(22f, -22f), new Vector2(340f, 210f));
            mMoney = Line(info, "Money", "", 30, amber, new Vector2(0f, 1f), new Vector2(14f, -14f));
            mDayClock = Line(info, "DayClock", "", 22, white, new Vector2(0f, 1f), new Vector2(14f, -56f));
            mPassengers = Line(info, "Passengers", "", 22, white, new Vector2(0f, 1f), new Vector2(14f, -90f));
            mFuelText = Line(info, "FuelText", "", 20, soft, new Vector2(0f, 1f), new Vector2(14f, -124f));
            MakeBar(info, new Vector2(16f, -160f), new Vector2(300f, 16f), out mFuelFill);

            // ---- top-center: route info
            RectTransform routePanel = Panel(root, "RoutePanel", new Vector2(0.5f, 1f), new Vector2(0f, -16f), new Vector2(760f, 112f));
            mRouteTitle = Center(Line(routePanel, "RouteTitle", "", 20, amber, new Vector2(0.5f, 1f), new Vector2(0f, -12f)));
            mNext = Center(Line(routePanel, "Next", "", 26, white, new Vector2(0.5f, 1f), new Vector2(0f, -44f)));
            mDistEta = Center(Line(routePanel, "DistEta", "", 19, soft, new Vector2(0.5f, 1f), new Vector2(0f, -78f)));

            // ---- bottom-right: speed, gear, rpm, doors, blinkers
            RectTransform dash = Panel(root, "DashPanel", new Vector2(1f, 0f), new Vector2(-22f, 22f), new Vector2(420f, 200f));
            mSpeed = Line(dash, "Speed", "0 km/h", 46, white, new Vector2(1f, 1f), new Vector2(-14f, -10f));
            mGear = Line(dash, "Gear", "D1", 26, amber, new Vector2(1f, 1f), new Vector2(-14f, -66f));
            mDoorState = Line(dash, "DoorState", "", 18, soft, new Vector2(1f, 1f), new Vector2(-14f, -140f));
            MakeBar(dash, new Vector2(-344f, -102f), new Vector2(330f, 15f), out mRpmFill);
            mBlinkerL = Icon(dash, "BlinkerL", new Vector2(-120f, -32f), new Vector2(34f, 16f));
            mBlinkerR = Icon(dash, "BlinkerR", new Vector2(-80f, -32f), new Vector2(34f, 16f));

            // ---- bottom-left: controls help
            RectTransform hints = Panel(root, "HintsPanel", new Vector2(0f, 0f), new Vector2(22f, 22f), new Vector2(430f, 380f));
            mHints = hints;
            Line(hints, "HintsTitle", Loc.Get("ctl.title"), 20, amber, new Vector2(0f, 1f), new Vector2(14f, -10f));
            for (int i = 0; i <= 9; i++)
            {
                Line(hints, "Ctl" + i, Loc.Get("ctl." + i), 16, soft, new Vector2(0f, 1f), new Vector2(14f, -40f - i * 22f));
            }
            Line(hints, "CtlPad", Loc.Get("ctl.pad"), 15, new Color(0.7f, 0.75f, 0.8f), new Vector2(0f, 1f), new Vector2(14f, -266f));

            // ---- bottom-center: contextual prompt
            mPrompt = Center(Line(root, "Prompt", "", 24, amber, new Vector2(0.5f, 0f), new Vector2(0f, 34f)));

            // ---- toasts (below the route panel)
            RectTransform toasts = Panel(root, "Toasts", new Vector2(0.5f, 1f), new Vector2(0f, -150f), new Vector2(900f, 100f));
            for (int i = 0; i < mToasts.Length; i++)
            {
                mToasts[i] = Center(Line(toasts, "Toast" + i, "", 22, white, new Vector2(0.5f, 1f), new Vector2(0f, -i * 30f)));
            }

            // ---- money ticker (per boarding passenger)
            mMoneyTicker = Center(Line(root, "MoneyTicker", "", 26, amber, new Vector2(0.5f, 0.5f), new Vector2(0f, 150f)));

            BuildPauseMenu(root);
        }

        private void BuildPauseMenu(Transform root)
        {
            GameObject overlayGo = new GameObject("PauseOverlay", typeof(RectTransform));
            RectTransform overlay = (RectTransform)overlayGo.transform;
            overlay.SetParent(root, false);
            overlay.anchorMin = Vector2.zero;
            overlay.anchorMax = Vector2.one;
            overlay.offsetMin = Vector2.zero;
            overlay.offsetMax = Vector2.zero;
            Image dim = overlayGo.AddComponent<Image>();
            dim.color = new Color(0f, 0f, 0f, 0.66f);

            Center(Line(overlay, "PauseTitle", Loc.Get("pause.title"), 42, Color.white, new Vector2(0.5f, 0.5f), new Vector2(0f, 150f)));
            Button resume = MakeButton(overlay, "Resume", Loc.Get("pause.resume"), new Vector2(0f, 40f), new Vector2(340f, 54f), OnResume);
            Button restart = MakeButton(overlay, "Restart", Loc.Get("pause.restart"), new Vector2(0f, -24f), new Vector2(340f, 54f), OnRestart);
            Button quit = MakeButton(overlay, "Quit", Loc.Get("pause.quit"), new Vector2(0f, -88f), new Vector2(340f, 54f), OnQuit);
            mPauseOverlay = overlayGo;
            overlayGo.SetActive(false);
        }

        private void Update()
        {
            GameManager mgr = GameManager.Instance;
            if (mgr == null || mBus == null) return;

            mMoney.text = Fmt.Rupiah(mEconomy.MoneyRp);
            mDayClock.text = Loc.Get("hud.day", mgr.Day) + "  -  " + Fmt.Clock(mDayNight.Hour);
            mPassengers.text = Loc.Get("hud.passengers") + "  " + mEconomy.Onboard + "/" + mCfg.busCapacity;
            mFuelText.text = Loc.Get("hud.fuel") + "  " + Mathf.RoundToInt(mFuel.Fraction * 100f) + "%";
            mFuelFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(mFuel.Fraction), 1f);
            mFuelFill.color = (mFuel.Fraction < 0.2f) ? new Color(0.95f, 0.3f, 0.25f) : new Color(0.35f, 0.85f, 0.4f);

            mRouteTitle.text = Loc.Get("route.name");
            mNext.text = Loc.Get("hud.next") + ":  " + mRoute.Current.StationName;
            float dist = mRoute.DistanceToNextM;
            string compass = Compass(mgr.Bus.transform.position, mRoute.Current.BoardingPoint);
            mDistEta.text = Fmt.Meters(dist) + "   |   " + Loc.Get("eta", Fmt.SecondsAsClock(mRoute.EtaSeconds))
                          + "   |   " + compass;

            mSpeed.text = mBus.SpeedKmh.ToString("0") + " km/h";
            mGear.text = mBus.GearLabel;
            mRpmFill.rectTransform.anchorMax = new Vector2(mBus.EngineRpmNorm, 1f);
            mDoorState.text = mBus.DoorsOpen ? Loc.Get("hud.doors.open") : Loc.Get("hud.doors.closed");

            bool blink = (Time.unscaledTime % 0.9f) < 0.45f;
            mBlinkerL.color = mBus.BlinkerLeft ? (blink ? Orange : DimOrange) : Faint;
            mBlinkerR.color = mBus.BlinkerRight ? (blink ? Orange : DimOrange) : Faint;

            if (Time.unscaledTime > mTickerUntil && mMoneyTicker.text.Length > 0) mMoneyTicker.text = "";
            UpdateToasts();
        }

        private static readonly Color Orange = new Color(1f, 0.62f, 0.1f, 0.95f);
        private static readonly Color DimOrange = new Color(0.55f, 0.35f, 0.12f, 0.8f);
        private static readonly Color Faint = new Color(1f, 1f, 1f, 0.14f);

        private void UpdateToasts()
        {
            for (int i = 0; i < mToasts.Length; i++)
            {
                float age = Time.unscaledTime - mToastTimes[i];
                bool show = !string.IsNullOrEmpty(mToastMsgs[i]) && age < 4f && age >= 0f;
                mToasts[i].text = show ? mToastMsgs[i] : "";
                float alpha = show ? Mathf.Clamp01(1.5f - Mathf.Max(0f, age - 2.6f)) : 0f;
                Color c = mToasts[i].color;
                c.a = alpha;
                mToasts[i].color = c;
            }
        }

        public void ShowToast(string message)
        {
            if (message == null) return;
            for (int i = mToastMsgs.Length - 1; i > 0; i--)
            {
                mToastMsgs[i] = mToastMsgs[i - 1];
                mToastTimes[i] = mToastTimes[i - 1];
            }
            mToastMsgs[0] = message;
            mToastTimes[0] = Time.unscaledTime;
        }

        public void SetPrompt(string message)
        {
            if (mPrompt != null) mPrompt.text = message ?? "";
        }

        public void SetHintsVisible(bool visible)
        {
            mHintsVisible = visible;
            if (mHints != null) mHints.gameObject.SetActive(visible);
        }

        public void ShowPause(bool shown)
        {
            if (mPauseOverlay != null) mPauseOverlay.SetActive(shown);
        }

        private void OnPassengerBoarded(int onboardNow, int fareRp)
        {
            if (mMoneyTicker == null) return;
            mMoneyTicker.text = "+" + Fmt.Rupiah(fareRp);
            mTickerUntil = Time.unscaledTime + 1.3f;
        }

        private void OnResume()
        {
            GameManager mgr = GameManager.Instance;
            if (mgr != null) mgr.Resume();
        }

        private void OnRestart()
        {
            GameManager mgr = GameManager.Instance;
            if (mgr != null) mgr.RestartRoute();
        }

        private void OnQuit()
        {
            Application.Quit();
        }

        // ---- construction helpers -------------------------------------------------

        /// <summary>Mark a HUD text as centered around its anchor point.</summary>
        private static Text Center(Text t)
        {
            t.alignment = TextAnchor.UpperCenter;
            return t;
        }

        private static RectTransform Panel(Transform parent, string name, Vector2 anchor, Vector2 offset, Vector2 size)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            RectTransform rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = anchor;
            rt.anchoredPosition = offset;
            rt.sizeDelta = size;
            return rt;
        }

        private static Text Line(Transform parent, string name, string text, int size, Color color,
                                 Vector2 anchor, Vector2 offset)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            Text t = go.AddComponent<Text>();
            t.font = UiFonts.Default();
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.alignment = TextAnchor.UpperLeft;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.supportRichText = false;
            RectTransform rt = t.rectTransform;
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = anchor;
            rt.anchoredPosition = offset;
            rt.sizeDelta = new Vector2(0f, size + 6f);
            return t;
        }

        private static Image Icon(Transform parent, string name, Vector2 offset, Vector2 size)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            RectTransform rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = offset;
            rt.sizeDelta = size;
            Image img = go.AddComponent<Image>();
            img.color = Faint;
            return img;
        }

        private static void MakeBar(RectTransform parent, Vector2 offset, Vector2 size, out Image fill)
        {
            GameObject bgGo = new GameObject("Bar", typeof(RectTransform));
            RectTransform bg = (RectTransform)bgGo.transform;
            bg.SetParent(parent, false);
            bg.anchorMin = new Vector2(0f, 1f);
            bg.anchorMax = new Vector2(0f, 1f);
            bg.pivot = new Vector2(0f, 1f);
            bg.anchoredPosition = offset;
            bg.sizeDelta = size;
            Image bgImg = bgGo.AddComponent<Image>();
            bgImg.color = new Color(0f, 0f, 0f, 0.55f);

            GameObject fillGo = new GameObject("Fill", typeof(RectTransform));
            RectTransform fillRt = (RectTransform)fillGo.transform;
            fillRt.SetParent(bg, false);
            fillRt.anchorMin = Vector2.zero;
            fillRt.anchorMax = Vector2.one;
            fillRt.offsetMin = new Vector2(2f, 2f);
            fillRt.offsetMax = new Vector2(-2f, -2f);
            fill = fillGo.AddComponent<Image>();
            fill.color = new Color(0.35f, 0.85f, 0.4f);
        }

        private static Button MakeButton(Transform parent, string name, string label, Vector2 offset,
                                         Vector2 size, UnityEngine.Events.UnityAction onClick)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            RectTransform rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = offset;
            rt.sizeDelta = size;
            Image img = go.AddComponent<Image>();
            img.color = new Color(0.14f, 0.17f, 0.22f, 0.95f);
            Button btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            Text t = go.AddComponent<Text>();
            t.font = UiFonts.Default();
            t.text = label;
            t.fontSize = 22;
            t.color = Color.white;
            t.alignment = TextAnchor.MiddleCenter;
            t.supportRichText = false;
            if (onClick != null) btn.onClick.AddListener(onClick);
            return btn;
        }

        private static string Compass(Vector3 from, Vector3 to)
        {
            Vector3 d = to - from;
            d.y = 0f;
            if (d.sqrMagnitude < 1f) return "";
            float angle = Vector3.SignedAngle(Vector3.forward, d, Vector3.up);
            if (angle < 0f) angle += 360f;
            int sector = Mathf.RoundToInt(angle / 45f) % 8;
            return Loc.Get("compass." + CompassKeys[sector]);
        }
    }
}
