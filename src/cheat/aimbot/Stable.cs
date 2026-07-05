using OsuParsers.Beatmaps;
using OsuParsers.Beatmaps.Objects;
using Osussist.src.config;
using Osussist.src.config.objects;
using Osussist.src.osu;
using Osussist.src.osu.helpers;
using Osussist.src.utils;
using System.Numerics;

namespace Osussist.src.cheat.aimbot
{
	public class Stable
	{
		private Logger logger { get; set; }
		private OsuSDK SDK { get; set; }
		private Mouse Mouse { get; set; }

		private int HitWin50;
		private int HitWin300;
		private int SongIndex;
		private int LastHitTime;
		private Beatmap? CurrentBeatmap;
		private int LastBeatmapId = -99;
		private HitObject? CurrentHitObject;
		private Vector2 LastOnNotePos = Vector2.Zero;

		public Stable(OsuSDK givenSDK)
		{
			SDK = givenSDK;
			Mouse = new Mouse(SDK);
			logger = Logger.LoggingInstance;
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

		public void Loop()
		{
			while (SDK.isGameFocused && !SDK.isPaused)
			{
				if (!SDK.isPlaying)
				{
					Thread.Sleep(10);
					continue;
				}

				if (SDK.isPlaying)
				{
					CurrentBeatmap = Relax.CurrentBeatmap;
					if (!IsBeatmapReady())
					{
						logger.Info("Aimbot.Stable", "No beatmap loaded, stopping aimbot");
						Thread.Sleep(250);
						continue;
					}
					Beatmap beatmap = CurrentBeatmap!;
					if (LastBeatmapId != beatmap.MetadataSection.BeatmapID)
					{
						LastBeatmapId = beatmap.MetadataSection.BeatmapID;
						logger.Info("Aimbot.Stable", $"Loaded beatmap: {beatmap.MetadataSection.Artist} - {beatmap.MetadataSection.Title} [{beatmap.MetadataSection.Version}]");
					}
					HitWin50 = SDK.HitWindow50(beatmap.DifficultySection.OverallDifficulty);
					HitWin300 = SDK.HitWindow300(beatmap.DifficultySection.OverallDifficulty);

					ResetLoop();
					if (CurrentHitObject == null)
					{
						Thread.Sleep(250);
						continue;
					}

					while ((SDK.isGameFocused && !SDK.isPaused)
						&& SongIndex >= 0
						&& SongIndex < beatmap.HitObjects.Count
						&& CurrentHitObject != null)
					{
						if (!SDK.isPlaying)
						{
							logger.Info("Aimbot.Stable", "Game is not playing, stopping aimbot");
							CurrentHitObject = null;
							break;
						}
						else if (SDK.isPaused || !SDK.isGameFocused)
						{
							logger.Info("Aimbot.Stable", "Game is paused or not focused, stopping aimbot");
							CurrentHitObject = null;
							break;
						}
						else
						{
							int possibleTime = SDK.CurrentTime + Config.config.osusettings.audiooffset;
							if (possibleTime < LastHitTime)
							{
								logger.Debug("Aimbot.Stable", "Detected time travel, resetting aimbot");
								ResetLoop();
								if (CurrentHitObject == null)
									break;
							}
							else
							{
								if (CurrentHitObject != null)
								{
									if (possibleTime >= CurrentHitObject.StartTime - HitWin50)
									{
										if (possibleTime <= CurrentHitObject.StartTime + HitWin300)
										{
											Vector2 hitObject;
											if (Config.config.aimbotsettings.hardrockenabled)
												hitObject = SDK.GetHRHitObjectPos(CurrentHitObject);
											else
												hitObject = SDK.GetRealHitObjectPos(CurrentHitObject);

											logger.Debug("Aimbot.Stable", $"Hitobject found at {hitObject.X}, {hitObject.Y}");
											if (!Logic.isHoldingKeys && Logic.isAimbotEnabled && SDK.GetRealMousePosition().LengthRelativeTo(hitObject) <= Config.config.aimbotsettings.fovsize)
											{
												LastOnNotePos = hitObject;
												PerformMove(hitObject);
											}
										}
										else
										{
											logger.Debug("Aimbot.Stable", "Missed hitobject, going to next object");
											NextObject();
										}
									}
								}
								else
								{
									logger.Debug("Aimbot.Stable", "No hitobject found, resetting aimbot");
									ResetLoop();
									if (CurrentHitObject == null)
										break;
								}
							}
						}

						Thread.Sleep(1);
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
					CurrentHitObject = null;
					logger.Warning("Aimbot.Stable", "Cannot reset aimbot loop because no beatmap or hitobjects are loaded.");
					return;
				}

				Beatmap beatmap = CurrentBeatmap!;
				SongIndex = ClosestHitObjectIndex;
				if (SongIndex < 0 || SongIndex >= beatmap.HitObjects.Count)
				{
					CurrentHitObject = null;
					logger.Warning("Aimbot.Stable", "No upcoming hitobjects found for the current song time.");
					return;
				}

				CurrentHitObject = beatmap.HitObjects[SongIndex];
				LastHitTime = -beatmap.GeneralSection.AudioLeadIn;
			}
			catch (Exception e)
			{
				logger.Error("Aimbot.Stable", $"Failed to reset loop: {e.Message}");
			}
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
			}
			else
			{
				CurrentHitObject = null;
			}
		}

        private void PerformMove(Vector2 hitObject)
        {
            switch (Config.config.aimbotsettings.algorithm)
            {
                case MouseAlgorithms.Steps:
                    Mouse.MoveAlgorithmSteps(hitObject);
                    for (int i = 1; i <= 3 && ClosestHitObjectIndex == SongIndex; i++)
                        Thread.Sleep(1);
                    break;
                case MouseAlgorithms.Bezier:
                    Mouse.MoveAlgorithmBezier(hitObject);
                    for (int i = 1; i <= 3 && ClosestHitObjectIndex == SongIndex; i++)
                        Thread.Sleep(1);
                    break;
                case MouseAlgorithms.Linear:
                    Mouse.MoveAlgorithmLinear(hitObject);
                    break;
                case MouseAlgorithms.Flick:
                    Mouse.MoveAlgorithmFlick(hitObject);
                    break;
                default:
                    logger.Warning("Aimbot.Stable", "Invalid mouse algorithm, defaulting to steps.");
                    Mouse.MoveAlgorithmSteps(hitObject);
                    break;
            }
        }
    }
}
