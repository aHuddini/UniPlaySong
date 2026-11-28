using Newtonsoft.Json;

namespace UniPlaySong.Audio
{
    // The renderer's headless analysis (UniPlaySongVisualizer.exe --analyze <pcm> <json>, native/visualizer/renderer.cpp
    // AnalyzeToJson): every number the visualizer keeps for a song. VabWriter turns it into the .vab the visualizer
    // reads. Numbers arrive as JSON doubles printed with %.17g, so floats and small ints come back exactly.
    internal sealed class SongAnalysisJson
    {
        [JsonProperty("map")] public MapPart Map { get; set; }
        [JsonProperty("beats")] public BeatsPart Beats { get; set; }
        [JsonProperty("layers")] public LayersPart Layers { get; set; }

        internal sealed class MapPart
        {
            [JsonProperty("fr")] public double Fr { get; set; }
            [JsonProperty("beat")] public double Beat { get; set; }
            [JsonProperty("offset")] public double Offset { get; set; }
            [JsonProperty("bpm")] public double Bpm { get; set; }
            [JsonProperty("section")] public double[] Section { get; set; }
            [JsonProperty("tension")] public double[] Tension { get; set; }
            [JsonProperty("drops")] public double[] Drops { get; set; }
        }

        internal sealed class BeatsPart
        {
            [JsonProperty("bpm")] public double Bpm { get; set; }
            [JsonProperty("period")] public double Period { get; set; }
            [JsonProperty("barPhase")] public int BarPhase { get; set; }
            [JsonProperty("beats")] public double[] Beats { get; set; }
            [JsonProperty("strength")] public double[] Strength { get; set; }
        }

        internal sealed class LayersPart
        {
            [JsonProperty("fr")] public double Fr { get; set; }
            [JsonProperty("pad")] public double[] Pad { get; set; }
            [JsonProperty("melF")] public double[] MelF { get; set; }
            [JsonProperty("melS")] public double[] MelS { get; set; }
            [JsonProperty("harm")] public double[] Harm { get; set; }
            [JsonProperty("clarity")] public double[] Clarity { get; set; }
            [JsonProperty("secStart")] public double[] SecStart { get; set; }
            [JsonProperty("secEnd")] public double[] SecEnd { get; set; }
            [JsonProperty("secLabel")] public double[] SecLabel { get; set; }
            [JsonProperty("chord")] public double[] Chord { get; set; }
            [JsonProperty("chordAng")] public double[] ChordAng { get; set; }
            [JsonProperty("mode")] public double[] Mode { get; set; }
            [JsonProperty("away")] public double[] Away { get; set; }
            [JsonProperty("bassNote")] public double[] BassNote { get; set; }
            [JsonProperty("bassConf")] public double[] BassConf { get; set; }
            [JsonProperty("keyRoot")] public int KeyRoot { get; set; }
            [JsonProperty("keyMinor")] public int KeyMinor { get; set; }
            [JsonProperty("bassHome")] public int BassHome { get; set; }
        }

        public static SongAnalysisJson Parse(string json) => JsonConvert.DeserializeObject<SongAnalysisJson>(json);
    }
}
