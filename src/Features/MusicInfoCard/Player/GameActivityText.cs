using System;

namespace UniPlaySong.Features.MusicInfoCard.Player
{
    // The card header's line for when the game itself was last launched (Playnite's last activity). Says "Game" so it
    // can't be read as the Details page's "since last heard", which is about the music.
    internal static class GameActivityText
    {
        public static string Line(DateTime? lastActivity, DateTime now)
        {
            if (lastActivity == null) return "Game never played";
            var last = lastActivity.Value;
            int days = (now.Date - last.Date).Days;
            if (days <= 0) return "Game played today";
            if (days == 1) return "Game last played yesterday";
            if (days < 7) return $"Game last played {days} days ago";
            if (days < 30) return Ago(days / 7, "week");
            int months = (now.Year - last.Year) * 12 + now.Month - last.Month - (now.Day < last.Day ? 1 : 0);
            return months < 12 ? Ago(Math.Max(1, months), "month") : Ago(months / 12, "year");
        }

        private static string Ago(int n, string unit) => $"Game last played {n} {unit}{(n == 1 ? "" : "s")} ago";
    }
}
