#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Hussars.Importer;
using Hussars.Skirmish;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Hussars.Game
{
    /// <summary>
    /// What the menu hands to the game scene, and the other way round: the lobby settings to play, or a save to resume, plus
    /// the saves folder and the Cossacks 3 install the player pointed at. Scenes are switched by name (both are in the build).
    /// </summary>
    public static class GameShell
    {
        public const string MenuScene = "Menu", GameScene = "Skirmish";
        private const string InstallKey = "hussars.install", LobbyKey = "hussars.lobby", AiKey = "hussars.ai";

        /// <summary>Set by the menu before the game scene loads: a fresh game ...</summary>
        public static SkirmishOptions? Options;
        /// <summary>... or a save to resume (wins over <see cref="Options"/>).</summary>
        public static SkirmishSave? Load;

        public static string SaveDir => Path.Combine(Application.persistentDataPath, "saves");

        public static GameInstall? Install()
        {
            var manual = PlayerPrefs.GetString(InstallKey, "");
            return (manual.Length > 0 ? InstallLocator.Find(manual) : null) ?? InstallLocator.Find();
        }

        public static bool SetInstall(string folder)
        {
            if (InstallLocator.Find(folder.Trim().Trim('"')) == null) return false;
            PlayerPrefs.SetString(InstallKey, folder.Trim().Trim('"'));
            PlayerPrefs.Save();
            return true;
        }

        public static void Play(SkirmishOptions options)
        {
            Options = options; Load = null;
            SceneManager.LoadScene(GameScene);
        }

        public static void Resume(SkirmishSave save)
        {
            Load = save; Options = save.Options;
            SceneManager.LoadScene(GameScene);
        }

        public static void ToMenu()
        {
            Options = null; Load = null;
            SceneManager.LoadScene(MenuScene);
        }

        // ---- the lobby's remembered choices (the original keeps the last custom game in the profile)

        public static (SkirmishOptions Options, int[] Ai) LoadLobby()
        {
            var options = SkirmishOptions.Decode(PlayerPrefs.GetString(LobbyKey, "")) ?? new SkirmishOptions { Seed = new System.Random().Next(1, 1000000) };
            var ai = PlayerPrefs.GetString(AiKey, "").Split(',').Select(t => int.TryParse(t, out var v) ? v : 0).ToArray();
            if (ai.Length != 7 || ai.All(v => v == 0)) ai = new[] { 1, 0, 0, 0, 0, 0, 0 };
            return (options, ai);
        }

        public static void SaveLobby(SkirmishOptions options, int[] ai)
        {
            PlayerPrefs.SetString(LobbyKey, options.Encode());
            PlayerPrefs.SetString(AiKey, string.Join(",", ai));
            PlayerPrefs.Save();
        }

        // ---- saved games

        public static List<(string Path, SkirmishSave Save)> Saves()
        {
            var list = new List<(string, SkirmishSave)>();
            if (Directory.Exists(SaveDir))
                foreach (var file in Directory.GetFiles(SaveDir, "*.hsav"))
                    if (SkirmishSave.Read(file) is SkirmishSave s) list.Add((file, s));
            return list.OrderByDescending(x => x.Item2.SavedAt).ToList();
        }

        public static string SavePath(string name)
        {
            var clean = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
            return Path.Combine(SaveDir, (clean.Length == 0 ? "game" : clean) + ".hsav");
        }
    }
}
