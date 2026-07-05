using OsuParsers.Beatmaps;
using OsuParsers.Beatmaps.Objects;
using OsuParsers.Enums;
using Osussist.src.config;
using Osussist.src.config.objects;
using Osussist.src.osu;
using Osussist.src.osu.enums;
using Osussist.src.osu.helpers;
using Osussist.src.utils;
using System.Numerics;
using System.Runtime.InteropServices;
using WindowsInput;
using WindowsInput.Native;

namespace Osussist.src.cheat
{
    public class Relax
    {
        #region NativeImports
        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);
        #endregion

        private Logger logger = Logger.LoggingInstance;
        private OsuSDK SDK { get; set; }

        public static Beatmap? CurrentBeatmap { get; private set; }
        private PlayStyles PlayStyle;
        private int HitWin50;
        private int HitWin100;
        private int HitWin300;

        private float HitScanMultiplier;
        private int HitScanMaxDistance;
        private float HitScanRadiusAdd;

        private float MaxBPM;
        private bool ShouldAlternate;
        private bool ShouldStartAlternate;

        private InputSimulator? InputSim;
        private VirtualKeyCode PrimaryKey;
        private VirtualKeyCode SecondaryKey;

        private int SongIndex;
        private bool IsHit;
        private VirtualKeyCode CurrentKey;
        private HitObject? CurrentHitObject;
        private int LastHitTime;
        private int LastHitScan;
        private Vector2 LastOnNotePos = Vector2.Zero;
        private ValueTuple<int, int> HitObjectTimings;

        private bool WasReleased = false;
        private int LastBeatmapId = -99;
        private static readonly Random random = new Random();

        private float HitObjectRadius
        {
            get
            {
                if (CurrentBeatmap == null)
                    return 0f;

                return SDK.GetHitObjectRadius(CurrentBeatmap);
            }
        }

        private int ClosestHitObjectIndex
        {
            get
            {
                if (!IsBeatmapReady())
                    return -1;

                Beatmap beatmap = CurrentBeatmap!;
                int currentTime = SDK.CurrentTime;
                for (int i = 0; i < beatmap.HitObjects.Count; i++)
                {
                    if (beatmap.HitObjects[i].StartTime >= currentTime)
                    {
                        return i;
                    }
                }
                return beatmap.HitObjects.Count;
            }
        }

        private bool IsBeatmapReady()
        {
            return CurrentBeatmap != null
                && CurrentBeatmap.HitObjects != null
                && CurrentBeatmap.HitObjects.Count > 0;
        }

        public Relax(OsuSDK givenSDK)
        {
            SDK = givenSDK;
        }

        public void Loop()
        {
            while (true)
            {
                if (!SDK.isPlaying)
                {
                    Thread.Sleep(10);
                    continue;
                }

                if (SDK.isPlaying)
                {
                    CurrentBeatmap = SDK.CurrentBeatmap;
                    if (!IsBeatmapReady())
                    {
                        logger.Error("Relax", $"CurrentBeatmap returned null, resetting database and relax");
                        Thread.Sleep(250);
                        continue;
                    }
                    Beatmap beatmap = CurrentBeatmap!;
                    if (LastBeatmapId != beatmap.MetadataSection.BeatmapID)
                    {
                        LastBeatmapId = beatmap.MetadataSection.BeatmapID;
                        logger.Info("Relax", $"Loaded beatmap: {beatmap.MetadataSection.Artist} - {beatmap.MetadataSection.Title} [{beatmap.MetadataSection.Version}]");
                    }

                    PlayStyle = Config.config.relaxsettings.playstyle;
                    HitWin50 = SDK.HitWindow50(beatmap.DifficultySection.OverallDifficulty);
                    HitWin100 = SDK.HitWindow100(beatmap.DifficultySection.OverallDifficulty);
                    HitWin300 = SDK.HitWindow300(beatmap.DifficultySection.OverallDifficulty);
                    HitScanMultiplier = Config.config.relaxsettings.hitscanmultiplier;
                    HitScanMaxDistance = Config.config.relaxsettings.hitscanmaxdistance;
                    HitScanRadiusAdd = (float)Config.config.relaxsettings.hitscanradiusadd;

                    float bpmModifier = (SDK.CurrentMods.HasFlag(Mods.DoubleTime) || 
                        SDK.CurrentMods.HasFlag(Mods.Nightcore)) ? 1.5f : (SDK.CurrentMods.HasFlag(Mods.HalfTime) ? 0.75f : 1f);
                    MaxBPM = (float)Config.config.relaxsettings.maxsingletapbpm / (bpmModifier / 2f);

                    InputSim = new InputSimulator();
                    PrimaryKey = Config.config.keybindings.primarykey;
                    SecondaryKey = Config.config.keybindings.secondarykey;

                    ResetLoop();
                    if (CurrentHitObject == null)
                    {
                        Thread.Sleep(250);
                        continue;
                    }

                    int actualTime = 0;

                    while ((SDK.isGameFocused && !SDK.isPaused)
                        && SongIndex >= 0
                        && SongIndex < beatmap.HitObjects.Count
                        && CurrentHitObject != null)
                    {
                        if (WasReleased)
                            WasReleased = false;

                        Thread.Sleep(1);
                        if (SDK.isPaused || !SDK.isGameFocused)
                        {
                            logger.Info("Relax", "Game is paused or not focused, stopping relax");
                            if (IsHit)
                            {
                                IsHit = false;
                                ReleaseKeys();
                            }
                        }
                        else if (!Config.config.relaxenabled)
                        {
                            logger.Info("Relax", "Relax is disabled, pausing relax");
                            if (IsHit)
                            {
                                IsHit = false;
                                ReleaseKeys();
                            }
                        }
                        else if (!SDK.isPlaying)
                        {
                            logger.Info("Relax", "Game is not playing, stopping relax");
                            IsHit = false;
                            ReleaseKeys();
                            CurrentHitObject = null;
                            break;
                        }
                        else
                        {
                            int possibleTime = SDK.CurrentTime + Config.config.osusettings.audiooffset;
                            if (possibleTime < LastHitTime)
                            {
                                logger.Debug("Relax", "Detected time travel, resetting relax");
                                ResetLoop();
                                ReleaseKeys();
                                if (CurrentHitObject == null)
                                    break;
                            }
                            else
                            {
                                if (CurrentHitObject != null && possibleTime >= CurrentHitObject.StartTime - HitWin50)
                                {
                                    logger.Debug("Relax", $"Hit hitobject at {CurrentHitObject.StartTime}ms");
                                    HitScanResult hitScanResult = GetHitScan(SongIndex);

                                    if (!IsHit && ((possibleTime >= CurrentHitObject.StartTime + HitObjectTimings.Item1
                                        && hitScanResult == HitScanResult.CanHit) || hitScanResult == HitScanResult.ShouldHit))
                                    {
                                        logger.Debug("Relax", $"Hit object hit: {CurrentHitObject.StartTime}");
                                        IsHit = true;
                                        actualTime = possibleTime;
                                        if (PlayStyle == PlayStyles.MouseOnly)
                                        {
                                            if (CurrentKey == PrimaryKey)
                                            {
                                                logger.Debug("Relax", "Left mouse button down");
                                                InputSim.Mouse.LeftButtonDown();
                                            }
                                            else
                                            {
                                                logger.Debug("Relax", "Right mouse button down");
                                                InputSim.Mouse.RightButtonDown();
                                            }
                                        }
                                        else if (PlayStyle == PlayStyles.TapX && !ShouldAlternate && !ShouldStartAlternate)
                                        {
                                            InputSim.Mouse.LeftButtonDown();
                                            CurrentKey = PrimaryKey;
                                            logger.Debug("Relax", $"Left mouse button down and current key is {CurrentKey}");
                                        }
                                        else
                                        {
                                            logger.Debug("Relax", $"Key down: {CurrentKey}");
                                            InputSim.Keyboard.KeyDown(CurrentKey);
                                        }
                                    }
                                    else if (IsHit && possibleTime >= ((CurrentHitObject is HitCircle) ? actualTime : CurrentHitObject.EndTime) + HitObjectTimings.Item2)
                                    {
                                        logger.Debug("Relax", "Hit object released");
                                        IsHit = false;
                                        NextObject();
                                        ReleaseKeys();
                                    }
                                    else if (!IsHit && hitScanResult == HitScanResult.Wait && possibleTime >= ((CurrentHitObject is HitCircle) ? CurrentHitObject.StartTime : (CurrentHitObject.EndTime + HitWin50)))
                                    {
                                        logger.Debug("Relax", "Missed hit object");
                                        NextObject();
                                    }
                                    LastHitTime = possibleTime;
                                }
                            }
                        }
                    }
                    if (!WasReleased)
                    {
                        ReleaseKeys();
                        WasReleased = true;
                    }
                    while (SDK.isPaused || !SDK.isGameFocused)
                    {
                        Thread.Sleep(5);
                    }
                }
            }
        }

        private void ResetLoop()
        {
            try
            {
                if (!IsBeatmapReady())
                {
                    SongIndex = -1;
                    IsHit = false;
                    CurrentHitObject = null;
                    logger.Warning("Relax", "Cannot reset relax loop because no beatmap or hitobjects are loaded.");
                    return;
                }

                Beatmap beatmap = CurrentBeatmap!;
                SongIndex = ClosestHitObjectIndex;
                if (SongIndex < 0 || SongIndex >= beatmap.HitObjects.Count)
                {
                    IsHit = false;
                    CurrentHitObject = null;
                    logger.Warning("Relax", "No upcoming hitobjects found for the current song time.");
                    return;
                }

                IsHit = false;
                CurrentKey = PrimaryKey;
                CurrentHitObject = beatmap.HitObjects[SongIndex];
                LastHitTime = -beatmap.GeneralSection.AudioLeadIn;
                UpdateAlternate();
                HitObjectTimings = RandomizeHitObjectTimings(SongIndex);
            }
            catch (Exception e)
            {
                logger.Error("Relax", $"Failed to reset loop: {e.Message}");
            }
        }

        private void UpdateAlternate()
        {
            if (!IsBeatmapReady() || CurrentHitObject == null || SongIndex < 0)
            {
                ShouldStartAlternate = false;
                ShouldAlternate = false;
                CurrentKey = PrimaryKey;
                return;
            }

            Beatmap beatmap = CurrentBeatmap!;
            HitObject? hitObject = (SongIndex > 0) ? beatmap.HitObjects[SongIndex - 1] : null;
            if (hitObject != null)
            {
                float timeDifference = CurrentHitObject.StartTime - hitObject.EndTime;
                if (timeDifference != 0)
                {
                    ShouldStartAlternate = (float)(6000 / timeDifference) >= MaxBPM;
                    ShouldAlternate = (float)(60000 / timeDifference) >= MaxBPM;
                }
                else
                {
                    ShouldStartAlternate = false;
                    ShouldAlternate = false;
                }
            }
            else
            {
                ShouldStartAlternate = false;
                ShouldAlternate = false;
            }

            if (ShouldAlternate || PlayStyle == PlayStyles.Alternate)
            {
                CurrentKey = (CurrentKey == PrimaryKey) ? SecondaryKey : PrimaryKey;
                return;
            }

            CurrentKey = PrimaryKey;
        }

        private void NextObject()
        {
            if (!IsBeatmapReady())
            {
                SongIndex = -1;
                CurrentHitObject = null;
                return;
            }

            Beatmap beatmap = CurrentBeatmap!;
            SongIndex++;
            if (SongIndex < beatmap.HitObjects.Count)
            {
                CurrentHitObject = beatmap.HitObjects[SongIndex];
                UpdateAlternate();
                HitObjectTimings = RandomizeHitObjectTimings(SongIndex);
            }
            else
            {
                CurrentHitObject = null;
            }
        }

        private void ReleaseKeys()
        {
            if (InputSim == null)
                return;

            InputSim.Keyboard.KeyUp(PrimaryKey);
            InputSim.Keyboard.KeyUp(SecondaryKey);
            InputSim.Mouse.LeftButtonUp();
            InputSim.Mouse.RightButtonUp();
        }

        private HitScanResult GetHitScan(int index)
        {
            if (!IsBeatmapReady())
                return HitScanResult.Wait;

            Beatmap beatmap = CurrentBeatmap!;
            if (index < 0 || index >= beatmap.HitObjects.Count)
                return HitScanResult.Wait;

            HitObject hitObject = beatmap.HitObjects[index];
            if (Config.config.relaxsettings.hardrockenabled || hitObject is Spinner)
                return HitScanResult.CanHit;

            if (LastHitScan != index)
            {
                LastHitScan = index;
                LastOnNotePos = Vector2.Zero;
            }

            float disnumPlayField = SDK.GetOsuMousePosition().LengthRelativeTo(hitObject.Position * SDK.OsuManager.WindowManager.PlayfieldRatio);
            float disnumNormal = SDK.GetOsuMousePosition().LengthRelativeTo(LastOnNotePos);
            if (disnumPlayField <= HitObjectRadius * HitScanMultiplier)
            {
                LastOnNotePos = SDK.GetOsuMousePosition();
                return HitScanResult.CanHit;
            }
            else if (LastOnNotePos != Vector2.Zero && disnumNormal <= (float)HitScanMaxDistance)
            {
                return HitScanResult.ShouldHit;
            }
            else if (hitObject is Slider && SDK.CurrentTime > hitObject.StartTime + HitWin50)
            {
                return HitScanResult.ShouldHit;
            }
            else if (disnumPlayField <= HitObjectRadius + HitScanRadiusAdd)
            {
                return HitScanResult.CanHit;
            }
            return HitScanResult.Wait;
        }

        private ValueTuple<int, int> RandomizeHitObjectTimings(int index)
        {
            if (!IsBeatmapReady())
                return (0, 0);

            Beatmap beatmap = CurrentBeatmap!;
            if (index < 0 || index >= beatmap.HitObjects.Count)
                return (0, 0);

            float timingAdjustmentFactor = random.NextFloat(1.0f, 1.2f);
            int timingOffset;
            if (Logic.isHitKeyPressed)
            {
                timingOffset = random.Next(-HitWin100 / 2, HitWin100 / 3 + 1);
            }
            else
            {
                int range = HitWin300 / (int)timingAdjustmentFactor;
                timingOffset = random.Next(-range, range + 1) - (range / 4);
                if (random.Next(0, 100) < 50)
                {
                    timingOffset -= random.Next(0, range / 2);
                }
            }
            int timingValue = random.Next(HitWin300, HitWin300 * 2);
            int additionalTiming = (beatmap.HitObjects[index] is HitCircle)
                ? timingValue
                : random.Next(-HitWin300 / 2, HitWin300 * 2 + 1);
            additionalTiming += random.Next(-HitWin300 / 3, HitWin300 / 3 + 1);
            return (timingOffset, additionalTiming);
        }
    }
}
