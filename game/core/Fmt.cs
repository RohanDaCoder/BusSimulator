using System;

namespace BusSimulator.Core;

/// <summary>
/// English number formatting — the ONE copy of every digits-with-separators
/// loop in the game (it was duplicated verbatim in Game.fmt_money and
/// title_screen._fmt_int before this module). Pure statics.
///
/// English conventions only, forever (AGENTS.md §0): "10,000" not "10.000",
/// "1.4 km" not "1,4 km". The pack's currency_symbol is PACK content and
/// is passed in by the caller — formatting stays engine-side English.
/// </summary>
public static class Fmt
{
    /// <summary>8000 -> "8,000" (English thousands separator).</summary>
    public static string Thousands(int v)
    {
        string s = v.ToString();
        string result = "";
        int count = 0;
        for (int i = s.Length - 1; i >= 0; i--)
        {
            result = s[i] + result;
            count += 1;
            if (count % 3 == 0 && i > 0)
                result = "," + result;
        }
        return result;
    }

    /// <summary>
    /// 10000 -> "10,000"; with a symbol, "$ 10,000" (the symbol is pack
    /// content, already upper-cased/left-aligned by whoever wrote
    /// gameplay.json).
    /// </summary>
    public static string Money(int v, string symbol = "")
    {
        string result = Thousands(v);
        return symbol != "" ? $"{symbol} {result}" : result;
    }

    /// <summary>412 -> "412 m"; 1420 -> "1.4 km" (English decimal point).</summary>
    public static string Dist(int d)
    {
        if (d < 1000)
            return $"{d} m";
        return $"{d / 1000.0:F1} km";
    }

    /// <summary>874.2 -> "874 m"; 1530.0 -> "1.5 km".</summary>
    public static string Km(float m)
    {
        if (m < 1000.0f)
            return $"{(int)m} m";
        return $"{m / 1000.0f:F1} km";
    }
}
