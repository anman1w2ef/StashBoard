using System;
using System.Runtime.CompilerServices;
using Sodalite.Api;
using UnityEngine.SceneManagement;

namespace StashBoard
{
	/// <summary>
	/// Leaderboards: once a board has been opened in a scene, no scores are sent to the Steam leaderboards until the next scene
	/// is loaded (items taken out of the stash skip Take and Hold's economy). The board itself still opens everywhere.
	/// Uses Sodalite's LeaderboardAPI.LeaderboardDisabled lock: Sodalite's Harmony prefix on Steamworks'
	/// SteamUserStats.UploadLeaderboardScore skips the upload while it is locked (checked in Sodalite 1.5.2), so it covers every
	/// mode that sends scores, not only Take and Hold.
	/// </summary>
	internal static class Scores
	{
		private static IDisposable _lock;
		private static bool _hooked, _failed;

		/// <summary>A board was opened: scores are off until the scene changes. True if they were on until now.</summary>
		public static bool BoardOpened()
		{
			if (_lock != null || _failed) return false;
			try
			{
				if (!_hooked)
				{
					SceneManager.sceneLoaded += OnSceneLoaded;
					_hooked = true;
				}
				_lock = TakeLock();
			}
			catch (Exception ex)
			{
				_failed = true;
				StashBoardPlugin.Log.LogError("Could not turn off leaderboard scores; scores may be sent after items were taken from the board: " + ex);
				return false;
			}
			StashBoardPlugin.Log.LogInfo("A board was opened: no scores are sent to the leaderboards until the next scene.");
			return true;
		}

		// Separate and not inlined: if Sodalite had no such lock, only this call fails (and is caught above).
		[MethodImpl(MethodImplOptions.NoInlining)]
		private static IDisposable TakeLock()
		{
			return LeaderboardAPI.LeaderboardDisabled.TakeLock();
		}

		private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
		{
			if (mode != LoadSceneMode.Single || _lock == null) return;
			try { _lock.Dispose(); }
			catch (Exception ex) { StashBoardPlugin.Log.LogWarning("Could not turn leaderboard scores on again: " + ex.Message); }
			_lock = null;
			StashBoardPlugin.Log.LogInfo("New scene: leaderboard scores are sent again (until a board is opened).");
		}
	}
}
