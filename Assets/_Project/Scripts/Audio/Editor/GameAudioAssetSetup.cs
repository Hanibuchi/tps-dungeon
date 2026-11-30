using System.IO;
using System.Linq;
using TpsDungeon.Audio.Authoring;
using TpsDungeon.Audio.Runtime;
using TpsDungeon.Audio.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.UIElements;

namespace TpsDungeon.Audio.Editor
{
    /// <summary>
    /// GameAudioConfig アセットと、自動起動用の GameAudio プレハブを作り直すエディタ専用ツール。
    /// ミキサーのグループやスナップショットへの参照を手で繋ぐと付け間違えるので、
    /// GameAudioMixerSetup が決めた名前を使ってここで機械的に紐付ける。
    ///
    /// 設定画面もこのプレハブの子として持たせている。シーンをまたいで生き残るので、
    /// どのシーンを再生しても Esc で音量設定を出せる。
    /// </summary>
    public static class GameAudioAssetSetup
    {
        public const string ConfigPath = "Assets/_Project/Settings/Audio/GameAudioConfig.asset";
        public const string PrefabPath = "Assets/_Project/Resources/Audio/GameAudio.prefab";
        public const string PanelSettingsPath = "Assets/_Project/Settings/UI/GamePanelSettings.asset";
        public const string ThemePath = "Assets/_Project/Settings/UI/GameRuntimeTheme.tss";
        public const string PanelUxmlPath = "Assets/_Project/UI/Audio/AudioSettingsPanel.uxml";
        public const string PreviewClipPath = "Assets/_Project/Audio/Placeholder/SE_Click.wav";
        public const string UiSoundsPath = "Assets/_Project/Settings/Audio/UiSounds.asset";

        /// <summary>UI の操作音の素材（効果音ラボ「ボタン・システム音」）。ThirdParty は git に上げないので、無ければクリップは空のまま。</summary>
        public const string UiSoundFolder = "Assets/ThirdParty/Sound/SoundEffect-Lab/UI/";

        private static readonly (string field, string file)[] UiSoundFiles =
        {
            ("hover", "カーソル移動9.mp3"),
            ("click", "決定ボタンを押す44.mp3"),
            ("back", "キャンセル1.mp3"),
            ("open", "メニューを開く2.mp3"),
            ("close", "キャンセル8.mp3"),
            ("tab", "カーソル移動5.mp3"),
            ("pick", "決定ボタンを押す44.mp3"),
            ("place", "決定ボタンを押す14.mp3"),
            ("denied", "ビープ音1.mp3"),
            ("discard", "キャンセル4.mp3"),
            ("reorder", "カーソル移動8.mp3"),
            ("toHand", "決定ボタンを押す14.mp3"),
            ("toBag", "決定ボタンを押す32.mp3"),
            // 魂の強化の画面。UI のフォルダの外の素材は、効果音ラボのフォルダからの道（../）で書く。
            ("soulGain", "決定ボタンを押す42.mp3"),
            ("soulBank", "../Character/ひらめく2.mp3"),
            ("unlock", "決定ボタンを押す18.mp3"),
            ("reveal", "../きらーん2.mp3"),
            ("soulSpend", "決定ボタンを押す42.mp3"),
            // 持ち越しの画面
            ("carryLost", "キャンセル9.mp3"),
            // 店の画面
            ("coin", "../Shop/お金を落とす2.mp3"),
        };

        [MenuItem("Tools/TPS Dungeon/音/音の設定とプレハブを作る", false, 601)]
        public static void GenerateFromMenu()
        {
            Debug.Log(Generate());
        }

        /// <summary>設定アセットとプレハブを作り直して、何をしたかのログを返す。</summary>
        public static string Generate()
        {
            var mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(GameAudioMixerSetup.MixerPath);
            if (mixer == null)
            {
                return "先に Generate Game Audio Mixer を実行すること。ミキサーが無い: " + GameAudioMixerSetup.MixerPath;
            }

            GameAudioConfig config = LoadOrCreateConfig();
            UiSoundSet uiSounds = LoadOrCreateUiSounds(out string uiSoundLog);
            WireConfig(config, mixer, uiSounds);

            PanelSettings panelSettings = LoadOrCreatePanelSettings();
            GameObject prefab = CreateOrUpdatePrefab(config, panelSettings);

            AssetDatabase.SaveAssets();
            return "オーディオの設定一式を用意した:\n  " + ConfigPath + "\n  " + PanelSettingsPath + "\n  " + PrefabPath
                   + "\n  prefab=" + (prefab != null ? prefab.name : "作成失敗")
                   + "\n  " + UiSoundsPath + ": " + uiSoundLog;
        }

        private static GameAudioConfig LoadOrCreateConfig()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath));

            var config = AssetDatabase.LoadAssetAtPath<GameAudioConfig>(ConfigPath);
            if (config != null) return config;

            config = ScriptableObject.CreateInstance<GameAudioConfig>();
            AssetDatabase.CreateAsset(config, ConfigPath);
            return config;
        }

        /// <summary>
        /// UI の操作音の組。無ければ作り、空のクリップだけ素材の場所から埋める（手で差し替えたクリップと音量はそのまま）。
        /// </summary>
        private static UiSoundSet LoadOrCreateUiSounds(out string log)
        {
            var set = AssetDatabase.LoadAssetAtPath<UiSoundSet>(UiSoundsPath);
            if (set == null)
            {
                set = ScriptableObject.CreateInstance<UiSoundSet>();
                AssetDatabase.CreateAsset(set, UiSoundsPath);
            }

            var serialized = new SerializedObject(set);
            int filled = 0;
            var missing = new System.Collections.Generic.List<string>();
            foreach ((string field, string file) in UiSoundFiles)
            {
                SerializedProperty clip = serialized.FindProperty(field).FindPropertyRelative("clip");
                if (clip.objectReferenceValue != null) continue;

                var loaded = AssetDatabase.LoadAssetAtPath<AudioClip>(ResolveUiSound(file));
                if (loaded == null)
                {
                    missing.Add(file);
                    continue;
                }

                clip.objectReferenceValue = loaded;
                filled++;
            }

            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(set);
            log = filled + " 個のクリップを差した" + (missing.Count > 0 ? "。素材が無い: " + string.Join(", ", missing) : "");
            return set;
        }

        /// <summary>UI の音の素材の道。../ で始まれば効果音ラボのフォルダから。</summary>
        private static string ResolveUiSound(string file)
        {
            const string up = "../";
            if (!file.StartsWith(up, System.StringComparison.Ordinal)) return UiSoundFolder + file;
            string parent = UiSoundFolder.TrimEnd('/');
            parent = parent.Substring(0, parent.LastIndexOf('/') + 1);
            return parent + file.Substring(up.Length);
        }

        /// <summary>ミキサーのグループとスナップショットを名前で引いて設定に差す。</summary>
        private static void WireConfig(GameAudioConfig config, AudioMixer mixer, UiSoundSet uiSounds)
        {
            var serialized = new SerializedObject(config);
            serialized.FindProperty("mixer").objectReferenceValue = mixer;
            serialized.FindProperty("bgmGroup").objectReferenceValue = FindGroup(mixer, GameAudioMixerSetup.BgmGroupName);
            serialized.FindProperty("seGroup").objectReferenceValue = FindGroup(mixer, GameAudioMixerSetup.SeGroupName);
            serialized.FindProperty("uiGroup").objectReferenceValue = FindGroup(mixer, GameAudioMixerSetup.UiGroupName);
            serialized.FindProperty("uiVolumeParameter").stringValue = GameAudioMixerSetup.UiVolumeParam;
            serialized.FindProperty("uiSounds").objectReferenceValue = uiSounds;

            serialized.FindProperty("masterVolumeParameter").stringValue = GameAudioMixerSetup.MasterVolumeParam;
            serialized.FindProperty("bgmVolumeParameter").stringValue = GameAudioMixerSetup.BgmVolumeParam;
            serialized.FindProperty("seVolumeParameter").stringValue = GameAudioMixerSetup.SeVolumeParam;

            serialized.FindProperty("defaultSnapshot").objectReferenceValue = mixer.FindSnapshot(GameAudioMixerSetup.DefaultSnapshotName);
            serialized.FindProperty("dungeonSnapshot").objectReferenceValue = mixer.FindSnapshot(GameAudioMixerSetup.DungeonSnapshotName);
            serialized.FindProperty("pausedSnapshot").objectReferenceValue = mixer.FindSnapshot(GameAudioMixerSetup.PausedSnapshotName);
            serialized.FindProperty("deadSnapshot").objectReferenceValue = mixer.FindSnapshot(GameAudioMixerSetup.DeadSnapshotName);

            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(config);
        }

        /// <summary>FindMatchingGroups はパスの部分一致なので、名前が完全一致するものだけ拾う。</summary>
        private static AudioMixerGroup FindGroup(AudioMixer mixer, string groupName)
        {
            return mixer.FindMatchingGroups(groupName).FirstOrDefault(group => group.name == groupName);
        }

        /// <summary>
        /// UI Toolkit の土台。テーマを差し忘れるとコントロールの見た目が当たらず画面が真っ白になる。
        /// </summary>
        private static PanelSettings LoadOrCreatePanelSettings()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PanelSettingsPath));

            var panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            if (panelSettings == null)
            {
                panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(panelSettings, PanelSettingsPath);
            }

            var theme = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(ThemePath);
            if (theme == null) Debug.LogWarning("ランタイムテーマが見つからない: " + ThemePath);

            panelSettings.themeStyleSheet = theme;
            panelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            // 1920x1080 だと文字も枠も小さすぎたので、基準を 2/3 にして UI 全体を 1.5 倍に見せる。
            panelSettings.referenceResolution = new Vector2Int(1280, 720);
            panelSettings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            panelSettings.match = 0.5f;
            EditorUtility.SetDirty(panelSettings);

            return panelSettings;
        }

        private static GameObject CreateOrUpdatePrefab(GameAudioConfig config, PanelSettings panelSettings)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PrefabPath));

            var root = new GameObject("GameAudio");
            try
            {
                var audio = root.AddComponent<GameAudio>();

                var serialized = new SerializedObject(audio);
                serialized.FindProperty("config").objectReferenceValue = config;
                serialized.ApplyModifiedPropertiesWithoutUndo();

                AddSettingsPanel(root, panelSettings);

                return PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        /// <summary>設定画面を GameAudio の子として組む。既定では閉じた状態。</summary>
        private static void AddSettingsPanel(GameObject root, PanelSettings panelSettings)
        {
            var holder = new GameObject("Settings Panel");
            holder.transform.SetParent(root.transform, false);

            var document = holder.AddComponent<UIDocument>();
            document.panelSettings = panelSettings;
            document.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(PanelUxmlPath);

            var panel = holder.AddComponent<AudioSettingsPanel>();
            var serialized = new SerializedObject(panel);
            serialized.FindProperty("previewClip").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<AudioClip>(PreviewClipPath);
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
