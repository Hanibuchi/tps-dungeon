using System;
using System.Collections.Generic;
using System.IO;
using TpsDungeon.Map.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TpsDungeon.Party.Editor
{
    /// <summary>
    /// 階の高さ（Floors.csv の elevation）が取り込みで変わったら、高さで置き方が変わる物を合わせる。どれも作り直さず、手で直した所は残す。
    /// - 窓の外の景色（その階のシーンの [Scenery]）: 高さの差だけ上下に動かすだけ。中の配置には触らない。
    /// - 窓の外のもや（[Mist]）: 霧の設定（FogSettings）と高さから決まる物なので、霧の調節の窓と同じく置き直す。
    /// - 地上の塔: 段のメッシュ（Tower_L{n}）の中身だけ差し替える（<see cref="SurfaceTower.UpdateStoreyMeshes"/>）。塔の高さが変わるので地上のもやも置き直し、
    ///   死後の場所の逆さの塔（InvertedCastle。先端が一番低い所）は、先端の高さが変わらないよう塔の高さの差（× 縮尺）だけ動かす。
    /// シーンは開いていなければ追加で開いて直し、保存して閉じる。開いていて未保存の変更があるシーンと、失敗したものは、やり残しとして
    /// Library に書いて残し、メニュー「<see cref="RetryMenu"/>」でやり直せる（高さはもう書き換わっているので、CSV を保存し直しても差は出ない）。
    /// Play 中に取り込んだら、Play を終えてから回す。
    /// </summary>
    [InitializeOnLoad]
    public static class FloorElevationSync
    {
        private const string RetryMenu = "Tools/TPS Dungeon/シーン/階の高さに合わせ直す（やり残し）";
        private const string ScenesFolder = "Assets/_Project/Scenes";
        private const string AfterlifeScenePath = ScenesFolder + "/Afterlife.unity";
        private const string TowerMeshFolder = ScenesFolder + "/Surface";
        private const string PendingPath = "Library/TpsDungeon/FloorElevationPending.json";
        // 死後の場所の逆さの塔の縮尺（AfterlifeSceneBuilder で作ったときの値。InvertedCastle の localScale と同じ）。
        private const float InvertedCastleScale = 0.7f;

        private const string FloorKind = "floor";
        private const string TowerKind = "tower";
        private const string SurfaceMistKind = "surface_mist";
        private const string AfterlifeKind = "afterlife";

        /// <summary>やり残しの 1 件。floor は階のシーンの景色を delta だけ動かしてもやを置き直す、afterlife は逆さの塔を delta だけ動かす。</summary>
        [Serializable]
        private sealed class Job
        {
            public string kind;
            public string scene;
            public float delta;
        }

        [Serializable]
        private sealed class JobList
        {
            public List<Job> jobs = new List<Job>();
        }

        static FloorElevationSync()
        {
            FloorCsvImporter.ElevationChanged -= OnElevationChanged;
            FloorCsvImporter.ElevationChanged += OnElevationChanged;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private static void OnElevationChanged(IReadOnlyList<FloorCsvImporter.ElevationChange> changes)
        {
            List<Job> jobs = Load();
            foreach (FloorCsvImporter.ElevationChange change in changes)
            {
                Job same = jobs.Find(j => j.kind == FloorKind && j.scene == change.SceneName);
                if (same != null) same.delta += change.To - change.From;
                else jobs.Add(new Job { kind = FloorKind, scene = change.SceneName, delta = change.To - change.From });
            }
            if (!jobs.Exists(j => j.kind == TowerKind)) jobs.Add(new Job { kind = TowerKind });
            if (!jobs.Exists(j => j.kind == SurfaceMistKind)) jobs.Add(new Job { kind = SurfaceMistKind });
            Save(jobs);

            // 取り込みの途中でシーンを開かないよう、落ち着いてから。
            EditorApplication.delayCall -= RunFromCallback;
            EditorApplication.delayCall += RunFromCallback;
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredEditMode && Load().Count > 0) RunFromCallback();
        }

        private static void RunFromCallback()
        {
            // Play 中はシーンを開けないので、Play を終えたとき（OnPlayModeChanged）に回す。
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            string result = Run();
            if (result != null) Debug.Log(result);
        }

        [MenuItem(RetryMenu, false, 216)]
        private static void RetryFromMenu()
        {
            string result = Run();
            Debug.Log(result ?? "階の高さに合わせるやり残しは無い。");
        }

        [MenuItem(RetryMenu, true)]
        private static bool CanRetry() => !EditorApplication.isPlayingOrWillChangePlaymode && Load().Count > 0;

        /// <summary>やり残しを順に回し、何をしたかを返す。できなかったものは残す。やり残しが無ければ null。</summary>
        private static string Run()
        {
            List<Job> jobs = Load();
            if (jobs.Count == 0) return null;

            FogSettings settings = FogSettings.LoadOrCreate();
            var lines = new List<string>();
            var left = new List<Job>();
            // 塔を先に（逆さの塔の動かす量が決まる）、地上のもやはそのあと（塔の高さを使う）、逆さの塔は最後。
            jobs.Sort((a, b) => Order(a.kind).CompareTo(Order(b.kind)));
            for (int i = 0; i < jobs.Count; i++)
            {
                Job job = jobs[i];
                try
                {
                    string result = RunJob(job, settings, jobs);
                    if (result == null)
                    {
                        left.Add(job);
                        lines.Add($"{Label(job)}: シーンに未保存の変更があるので、まだ直していない。保存してから「{RetryMenu}」を回すこと。");
                    }
                    else
                    {
                        lines.Add($"{Label(job)}: {result}");
                    }
                }
                catch (Exception e)
                {
                    left.Add(job);
                    lines.Add($"{Label(job)}: 失敗した（{e.Message}）。「{RetryMenu}」でやり直せる。");
                    Debug.LogException(e);
                }
            }
            AssetDatabase.SaveAssets();
            Save(left);

            string text = "階の高さに合わせて、窓の外の景色・もやと地上の塔を直した。\n" + string.Join("\n", lines);
            if (left.Count > 0) text += $"\nやり残し {left.Count} 件。";
            return text;
        }

        /// <summary>job を回して何をしたかを返す。シーンに未保存の変更があって回せなければ null。塔を差し替えたら逆さの塔の job を jobs に足す。</summary>
        private static string RunJob(Job job, FogSettings settings, List<Job> jobs)
        {
            switch (job.kind)
            {
                case FloorKind:
                    return EditScene($"{ScenesFolder}/{job.scene}.unity", scene =>
                    {
                        string moved = MoveRoot(scene, "[Scenery]", -job.delta, "景色");
                        string mist = FogWindow.BuildMist(scene, settings) ?? "階の設定（FloorBootstrap）が無いので、もやは置き直していない。";
                        return $"{moved} {mist}";
                    });
                case TowerKind:
                {
                    float before = TowerTop();
                    string result = SurfaceTower.UpdateStoreyMeshes();
                    float delta = TowerTop() - before;
                    if (!Mathf.Approximately(delta, 0f))
                    {
                        // 逆さの塔は上下逆さに縮めてあるので、塔のてっぺんが delta 上がると先端は delta × 縮尺だけ下がる。その分持ち上げる。
                        Job afterlife = jobs.Find(j => j.kind == AfterlifeKind);
                        if (afterlife == null) jobs.Add(new Job { kind = AfterlifeKind, delta = delta * InvertedCastleScale });
                        else afterlife.delta += delta * InvertedCastleScale;
                    }
                    return result;
                }
                case SurfaceMistKind:
                    return EditScene(SurfaceScene.ScenePath, scene => FogWindow.BuildMist(scene, settings));
                case AfterlifeKind:
                    return EditScene(AfterlifeScenePath, scene => MoveChild(scene, "InvertedCastle", job.delta, "逆さの塔"));
                default:
                    return $"知らない種類（{job.kind}）なので飛ばした。";
            }
        }

        private static int Order(string kind) => kind == FloorKind ? 0 : kind == TowerKind ? 1 : kind == SurfaceMistKind ? 2 : 3;

        private static string Label(Job job) => job.kind switch
        {
            FloorKind => $"{job.scene}（床 {job.delta:+0.##;-0.##} m）",
            TowerKind => "地上の塔",
            SurfaceMistKind => "地上のもや",
            AfterlifeKind => "死後の場所の逆さの塔",
            _ => job.kind,
        };

        /// <summary>塔の段と土台のメッシュ全部の一番高い所（メッシュの座標）。逆さの塔を作ったときと同じ測り方。</summary>
        private static float TowerTop()
        {
            float top = float.NegativeInfinity;
            foreach (string name in new[] { "Tower_Base", "Tower_L1", "Tower_L2", "Tower_L3", "Tower_L4", "Tower_L5" })
            {
                var mesh = AssetDatabase.LoadAssetAtPath<Mesh>($"{TowerMeshFolder}/{name}.asset");
                if (mesh != null) top = Mathf.Max(top, mesh.bounds.max.y);
            }
            return float.IsNegativeInfinity(top) ? 0f : top;
        }

        /// <summary>ルートの name を上へ dy だけ動かす。</summary>
        private static string MoveRoot(Scene scene, string name, float dy, string label)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                if (root.name != name) continue;
                root.transform.position += Vector3.up * dy;
                return $"{label}を {dy:+0.##;-0.##} m 動かした。";
            }
            return $"{label}（{name}）が無いので動かしていない。";
        }

        /// <summary>シーンのどこかにある name を上へ dy だけ動かす。</summary>
        private static string MoveChild(Scene scene, string name, float dy, string label)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name != name) continue;
                    t.position += Vector3.up * dy;
                    return $"{label}を {dy:+0.##;-0.##} m 動かした。";
                }
            }
            return $"{label}（{name}）が無いので動かしていない。";
        }

        /// <summary>
        /// path のシーンで edit を回して保存する。開いていなければ追加で開き、終わったら元どおり閉じる（階層にあって読み込んでいないだけなら、読み込みを外すだけ）。
        /// 開いていて未保存の変更があれば、その変更を巻き込まないよう何もせず null を返す。
        /// RenderSettings と新しく作る物はアクティブなシーンに入るので、回す間だけアクティブにする。
        /// </summary>
        private static string EditScene(string path, Func<Scene, string> edit)
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null) return $"{path} が無いので飛ばした。";

            Scene previous = SceneManager.GetActiveScene();
            Scene scene = SceneManager.GetSceneByPath(path);
            bool inHierarchy = scene.IsValid();
            bool wasLoaded = inHierarchy && scene.isLoaded;
            if (wasLoaded && scene.isDirty) return null;
            if (!wasLoaded) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);

            try
            {
                SceneManager.SetActiveScene(scene);
                string result = edit(scene);
                EditorSceneManager.MarkSceneDirty(scene);
                if (!EditorSceneManager.SaveScene(scene)) throw new IOException($"{path} を保存できなかった");
                return result;
            }
            finally
            {
                if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
                if (!wasLoaded) EditorSceneManager.CloseScene(scene, !inHierarchy);
            }
        }

        private static List<Job> Load()
        {
            if (!File.Exists(PendingPath)) return new List<Job>();
            try
            {
                return JsonUtility.FromJson<JobList>(File.ReadAllText(PendingPath))?.jobs ?? new List<Job>();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"{PendingPath} を読めなかったので、階の高さのやり残しは無いものとする: {e.Message}");
                return new List<Job>();
            }
        }

        private static void Save(List<Job> jobs)
        {
            if (jobs.Count == 0)
            {
                if (File.Exists(PendingPath)) File.Delete(PendingPath);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(PendingPath));
            File.WriteAllText(PendingPath, JsonUtility.ToJson(new JobList { jobs = jobs }, true));
        }
    }
}
