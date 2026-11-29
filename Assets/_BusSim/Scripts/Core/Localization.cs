using System.Collections.Generic;
using UnityEngine;

namespace BusSim
{
    /// <summary>
    /// Tiny string table with English ("en") and Bahasa Indonesia ("id") entries.
    /// Missing keys fall back to the key itself so a missing string is easy to spot.
    /// </summary>
    public static class Loc
    {
        private static readonly Dictionary<string, string> En = new Dictionary<string, string>
        {
            { "route.name", "Route 1 - City Loop" },
            { "welcome.1", "Welcome! Pick up waiting passengers at every halt." },
            { "welcome.2", "Stop at a halt, open the doors, let them board - mind the fuel." },
            { "hud.money", "Money" },
            { "hud.passengers", "Passengers" },
            { "hud.fuel", "Fuel" },
            { "hud.next", "Next stop" },
            { "hud.doors.open", "Doors: OPEN" },
            { "hud.doors.closed", "Doors: CLOSED" },
            { "hud.day", "Day {0}" },
            { "hud.gear.n", "N" },
            { "hud.rpm", "RPM" },
            { "prompt.openDoors", "[E] Open the doors to let passengers board" },
            { "prompt.closeDoors", "[E] Close the doors, then drive on" },
            { "prompt.boarding", "Boarding... {0}/{1}" },
            { "toast.arrived", "Arrived at {0}" },
            { "toast.boarded", "{0} boarded - +Rp {1}" },
            { "toast.alighted", "{0} passengers got off" },
            { "toast.full", "The bus is full - nobody else fits" },
            { "toast.doorsInterlock", "Close the doors before driving!" },
            { "toast.fuelLow", "Fuel is low - head back to the depot" },
            { "toast.fuelEmpty", "Out of fuel! Refuel at the depot" },
            { "toast.refueling", "Refueling..." },
            { "toast.refueled", "Tank full - Rp {0}" },
            { "toast.noMoneyFuel", "Not enough money for fuel" },
            { "toast.dayDone", "Day {0} done - fares Rp {1}, fuel Rp {2}" },
            { "toast.saved", "Progress saved" },
            { "toast.reset", "Bus returned to the depot" },
            { "toast.manualGear", "Manual mode - gearbox: {0}" },
            { "pause.title", "Paused" },
            { "pause.resume", "Resume" },
            { "pause.restart", "Restart route" },
            { "pause.quit", "Quit" },
            { "ctl.title", "Controls" },
            { "ctl.0", "W / S - accelerate / brake" },
            { "ctl.1", "A / D - steer" },
            { "ctl.2", "Space - handbrake" },
            { "ctl.3", "E - doors  |  C - camera" },
            { "ctl.4", "H - horn  |  F - headlights" },
            { "ctl.5", ", / . - turn signals" },
            { "ctl.6", "[ / ] - shift down / up" },
            { "ctl.7", "R - return to depot" },
            { "ctl.8", "Right mouse + move - orbit camera" },
            { "ctl.9", "Scroll - zoom  |  F1 - toggle this help" },
            { "ctl.pad", "Gamepad: left stick drive, A handbrake, B horn, X doors, Y camera, LB/RB gears, Start pause" },
            { "eta", "ETA {0}" },
            { "compass.N", "N" }, { "compass.NE", "NE" }, { "compass.E", "E" }, { "compass.SE", "SE" },
            { "compass.S", "S" }, { "compass.SW", "SW" }, { "compass.W", "W" }, { "compass.NW", "NW" },
        };

        private static readonly Dictionary<string, string> Id = new Dictionary<string, string>
        {
            { "route.name", "Rute 1 - Lingkar Kota" },
            { "welcome.1", "Selamat datang! Jemput penumpang yang menunggu di setiap halte." },
            { "welcome.2", "Berhenti di halte, buka pintu, naikkan penumpang - jaga bahan bakar." },
            { "hud.money", "Saldo" },
            { "hud.passengers", "Penumpang" },
            { "hud.fuel", "Bahan bakar" },
            { "hud.next", "Halte berikutnya" },
            { "hud.doors.open", "Pintu: TERBUKA" },
            { "hud.doors.closed", "Pintu: TERTUTUP" },
            { "hud.day", "Hari {0}" },
            { "hud.gear.n", "N" },
            { "hud.rpm", "RPM" },
            { "prompt.openDoors", "[E] Buka pintu agar penumpang naik" },
            { "prompt.closeDoors", "[E] Tutup pintu, lalu berangkat" },
            { "prompt.boarding", "Menaikkan... {0}/{1}" },
            { "toast.arrived", "Tiba di {0}" },
            { "toast.boarded", "{0} penumpang naik - +Rp {1}" },
            { "toast.alighted", "{0} penumpang turun" },
            { "toast.full", "Bus penuh - tidak ada tempat lagi" },
            { "toast.doorsInterlock", "Tutup pintu sebelum berjalan!" },
            { "toast.fuelLow", "Bahan bakar menipis - kembali ke depot" },
            { "toast.fuelEmpty", "Bahan bakar habis! Isi di depot" },
            { "toast.refueling", "Mengisi bahan bakar..." },
            { "toast.refueled", "Tangki penuh - Rp {0}" },
            { "toast.noMoneyFuel", "Uang tidak cukup untuk bahan bakar" },
            { "toast.dayDone", "Hari {0} selesai - tarif Rp {1}, bahan bakar Rp {2}" },
            { "toast.saved", "Progres tersimpan" },
            { "toast.reset", "Bus dikembalikan ke depot" },
            { "toast.manualGear", "Mode manual - gigi: {0}" },
            { "pause.title", "Jeda" },
            { "pause.resume", "Lanjutkan" },
            { "pause.restart", "Ulangi rute" },
            { "pause.quit", "Keluar" },
            { "ctl.title", "Kontrol" },
            { "ctl.0", "W / S - gas / rem" },
            { "ctl.1", "A / D - setir" },
            { "ctl.2", "Spasi - rem tangan" },
            { "ctl.3", "E - pintu  |  C - kamera" },
            { "ctl.4", "H - klakson  |  F - lampu" },
            { "ctl.5", ", / . - lampu sein" },
            { "ctl.6", "[ / ] - turun / naik gigi" },
            { "ctl.7", "R - kembali ke depot" },
            { "ctl.8", "Klik kanan + geser - orbit kamera" },
            { "ctl.9", "Scroll - zoom  |  F1 - bantuan ini" },
            { "ctl.pad", "Gamepad: stik kiri berkendara, A rem tangan, B klakson, X pintu, Y kamera, LB/RB gigi, Start jeda" },
            { "eta", "Tiba {0}" },
            { "compass.N", "U" }, { "compass.NE", "TL" }, { "compass.E", "T" }, { "compass.SE", "TG" },
            { "compass.S", "S" }, { "compass.SW", "BD" }, { "compass.W", "B" }, { "compass.NW", "BL" },
        };

        private static Dictionary<string, string> sTable = En;
        public static string Language = "en";

        public static void Init(string lang)
        {
            Language = (lang == "id") ? "id" : "en";
            sTable = (Language == "id") ? Id : En;
        }

        public static string Get(string key)
        {
            string value;
            return sTable.TryGetValue(key, out value) ? value : key;
        }

        public static string Get(string key, params object[] args)
        {
            try
            {
                return string.Format(Get(key), args);
            }
            catch (System.FormatException)
            {
                return Get(key);
            }
        }
    }

    /// <summary>Small culture-independent formatters (Rupiah grouping, clock, distances).</summary>
    public static class Fmt
    {
        public static string Rupiah(long value)
        {
            string sign = value < 0 ? "-" : "";
            string digits = System.Math.Abs(value).ToString();
            string grouped = "";
            int lead = digits.Length % 3;
            if (lead > 0) grouped = digits.Substring(0, lead);
            for (int i = lead; i < digits.Length; i += 3)
            {
                if (grouped.Length > 0) grouped += ".";
                grouped += digits.Substring(i, 3);
            }
            return "Rp " + sign + grouped;
        }

        public static string Meters(float meters)
        {
            if (meters >= 950f)
                return (meters / 1000f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " km";
            float m = Mathf.Clamp(meters, 0f, 999f);
            return ((int)m) + " m";
        }

        public static string Clock(float hours24)
        {
            int totalMinutes = Mathf.RoundToInt((((hours24 % 24f) + 24f) % 24f) * 60f) % 1440;
            return Two(totalMinutes / 60) + ":" + Two(totalMinutes % 60);
        }

        public static string SecondsAsClock(float seconds)
        {
            int total = Mathf.Max(0, Mathf.RoundToInt(seconds));
            return total >= 3600 ? (total / 3600) + "h " + Two((total % 3600) / 60) + "m"
                                 : Two(total / 60) + ":" + Two(total % 60);
        }

        private static string Two(int value)
        {
            return value < 10 ? "0" + value : value.ToString();
        }
    }
}
