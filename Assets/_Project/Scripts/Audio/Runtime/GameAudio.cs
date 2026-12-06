using System.Collections;
using TpsDungeon.Audio.Authoring;
using TpsDungeon.Audio.Data;
using UnityEngine;
using UnityEngine.Audio;

namespace TpsDungeon.Audio.Runtime
{
    /// <summary>
    /// 音を鳴らす窓口。シーンをまたいで 1 つだけ生き残る。
    /// Resources/Audio/GameAudio.prefab から自動で立ち上がるので、
    /// シーン側に何か置く必要はない。
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("TPS Dungeon/Game Audio")]
    public sealed class GameAudio : MonoBehaviour
    {
        /// <summary>Resources 以下のプレハブの場所。自動起動で使う。</summary>
        public const string ResourcePath = "Audio/GameAudio";

        [SerializeField, Tooltip("ミキサーと既定音量の設定。")]
        private GameAudioConfig config;

        [SerializeField, Min(1), Tooltip("同時に鳴らせる SE の数。足りなくなると一番古い音を止めて使い回す。")]
        private int seVoiceCount = 8;

        [SerializeField, Min(1), Tooltip("同時に鳴らせる足音の数。SE とは別に持つので、仲間が大勢歩いても戦闘の音を押し出さない。")]
        private int footstepVoiceCount = 6;

        [SerializeField, Min(1), Tooltip("同時に鳴らせる UI の操作音の数。SE とは別に持つので、戦闘の音に押し出されない。")]
        private int uiVoiceCount = 4;

        private AudioSource[] bgmSources;
        private AudioSource[] seSources;
        private int activeBgmIndex;
        private int nextSeIndex;
        private AudioSource[] footstepSources;
        private int nextFootstepIndex;
        private AudioSource[] uiSources;
        // 音量の BGM のスライダーを動かしたときの試し音。BGM のグループへ流し、BGM の音量で聞こえる。
        private AudioSource bgmPreviewSource;
        private int nextUiIndex;
        private readonly float[] lastUiPlayed = new float[System.Enum.GetValues(typeof(UiSound)).Length];
        private Coroutine bgmFade;
        // 今流している曲の音量（0〜1）。曲ごとに大きさが違うので、流すときに渡された値まで上げる（BGM のスライダーはミキサー側で掛かる）。
        private float bgmVolume = 1f;
        // StopBgm で止めている途中か。止めきる前に同じ曲を頼まれたら（同じ曲のシーンが続くとき）、止めるのをやめて戻す。
        private bool bgmStopping;

        /// <summary>唯一のインスタンス。起動前や終了後は null。</summary>
        public static GameAudio Instance { get; private set; }

        /// <summary>音量の読み書きはここ経由。</summary>
        public AudioVolumeController Volumes { get; private set; }

        public GameAudioConfig Config => config;

        /// <summary>今流れている BGM。何も流れていなければ null。</summary>
        public AudioClip CurrentBgm => bgmSources != null ? bgmSources[activeBgmIndex].clip : null;

        /// <summary>今流れている BGM に渡された、その曲だけの音量（PlayBgm の volume）。</summary>
        public float CurrentBgmVolume => bgmVolume;

        /// <summary>
        /// 最後に切り替えたスナップショット。設定画面が裏で切り替える分もここに入るので、
        /// 「今どの状態か」を知りたい側はローカルに覚えずにこれを読むこと。
        /// </summary>
        public AudioSnapshotId CurrentSnapshot { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Bootstrap()
        {
            if (Instance != null) return;

            var prefab = Resources.Load<GameObject>(ResourcePath);
            if (prefab == null)
            {
                Debug.LogWarning("GameAudio のプレハブが見つからない: Resources/" + ResourcePath);
                return;
            }

            Instantiate(prefab).name = prefab.name;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);

            if (config == null)
            {
                Debug.LogError("GameAudioConfig が設定されていないので音を鳴らせない。", this);
                return;
            }

            BuildSources();
            Volumes = new AudioVolumeController(config);
            TransitionTo(AudioSnapshotId.Default, 0f);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) Volumes?.Flush();
        }

        private void OnApplicationQuit()
        {
            Volumes?.Flush();
        }

        // ---- BGM -----------------------------------------------------------

        /// <summary>
        /// BGM を差し替える。clip が null なら止める。volume はこの曲だけの音量（0〜1。曲ごとの大きさの違いをそろえる）。
        /// 同じ曲が流れていれば流し直さず、音量だけ合わせる。
        /// </summary>
        public void PlayBgm(AudioClip clip, float fadeSeconds = -1f, float volume = 1f)
        {
            if (bgmSources == null) return;
            if (clip == null)
            {
                StopBgm(fadeSeconds);
                return;
            }

            volume = Mathf.Clamp01(volume);
            if (CurrentBgm == clip && bgmSources[activeBgmIndex].isPlaying)
            {
                if (!bgmStopping && Mathf.Approximately(bgmVolume, volume)) return;
                bgmStopping = false;
                bgmVolume = volume;
                StartFade(FadeSecondsOr(fadeSeconds), activeBgmIndex);
                return;
            }

            bgmStopping = false;
            bgmVolume = volume;
            int nextIndex = 1 - activeBgmIndex;
            AudioSource next = bgmSources[nextIndex];
            next.clip = clip;
            next.volume = 0f;
            next.Play();

            activeBgmIndex = nextIndex;
            StartFade(FadeSecondsOr(fadeSeconds), nextIndex);
        }

        /// <summary>BGM をフェードアウトさせて止める。</summary>
        public void StopBgm(float fadeSeconds = -1f)
        {
            if (bgmSources == null) return;
            bgmStopping = true;
            StartFade(FadeSecondsOr(fadeSeconds), -1);
        }

        private float FadeSecondsOr(float fadeSeconds)
        {
            return fadeSeconds >= 0f ? fadeSeconds : config.BgmCrossFadeSeconds;
        }

        private void StartFade(float seconds, int targetIndex)
        {
            if (bgmFade != null) StopCoroutine(bgmFade);
            bgmFade = StartCoroutine(FadeBgm(seconds, targetIndex));
        }

        /// <summary>targetIndex の音源を今の曲の音量（bgmVolume）へ、それ以外を 0 へ持っていく。-1 なら全部止める。</summary>
        private IEnumerator FadeBgm(float seconds, int targetIndex)
        {
            var from = new float[bgmSources.Length];
            for (int i = 0; i < bgmSources.Length; i++) from[i] = bgmSources[i].volume;

            for (float elapsed = 0f; elapsed < seconds; elapsed += Time.unscaledDeltaTime)
            {
                float t = seconds <= 0f ? 1f : Mathf.Clamp01(elapsed / seconds);
                for (int i = 0; i < bgmSources.Length; i++)
                {
                    bgmSources[i].volume = Mathf.Lerp(from[i], i == targetIndex ? bgmVolume : 0f, t);
                }

                yield return null;
            }

            for (int i = 0; i < bgmSources.Length; i++)
            {
                bgmSources[i].volume = i == targetIndex ? bgmVolume : 0f;
                if (i == targetIndex) continue;

                bgmSources[i].Stop();
                bgmSources[i].clip = null;
            }

            bgmFade = null;
        }

        // ---- SE ------------------------------------------------------------

        /// <summary>画面のどこで鳴っても同じに聞こえる SE。UI 音や通知向け。</summary>
        public void PlaySe(AudioClip clip, float volumeScale = 1f)
        {
            AudioSource source = TakeSeSource();
            if (source == null || clip == null) return;

            source.spatialBlend = 0f;
            source.PlayOneShot(clip, Mathf.Clamp01(volumeScale));
        }

        /// <summary>場所のある SE。足音や着弾音向け。</summary>
        public void PlaySeAt(AudioClip clip, Vector3 position, float volumeScale = 1f)
        {
            AudioSource source = TakeSeSource();
            if (source == null || clip == null) return;

            source.transform.position = position;
            source.spatialBlend = 1f;
            source.PlayOneShot(clip, Mathf.Clamp01(volumeScale));
        }

        /// <summary>足音・着地の音。SE と同じグループ（音量）へ流すが、音源は別に持つ。</summary>
        public void PlayFootstepAt(AudioClip clip, Vector3 position, float volumeScale = 1f)
        {
            if (footstepSources == null || clip == null) return;
            AudioSource source = Take(footstepSources, ref nextFootstepIndex);

            source.transform.position = position;
            source.PlayOneShot(clip, Mathf.Clamp01(volumeScale));
        }

        /// <summary>空いている音源を返す。全部埋まっていたら一番古いものを奪う。</summary>
        private AudioSource TakeSeSource()
        {
            return seSources != null ? Take(seSources, ref nextSeIndex) : null;
        }

        private static AudioSource Take(AudioSource[] sources, ref int next)
        {
            for (int i = 0; i < sources.Length; i++)
            {
                int index = (next + i) % sources.Length;
                if (sources[index].isPlaying) continue;

                next = (index + 1) % sources.Length;
                return sources[index];
            }

            AudioSource oldest = sources[next];
            next = (next + 1) % sources.Length;
            oldest.Stop();
            return oldest;
        }

        // ---- UI の操作音 ------------------------------------------------------

        /// <summary>
        /// UI の操作音を鳴らす。クリップと音量は設定の <see cref="GameAudioConfig.UiSounds"/> から引き、無ければ黙って返る。
        /// ポーズ中もこもらないグループへ流す。同じ音は短い間隔では鳴らし直さない（実時間で数える）。
        /// </summary>
        public void PlayUi(UiSound sound)
        {
            UiSoundSet set = config != null ? config.UiSounds : null;
            if (set == null || uiSources == null) return;

            UiSoundSet.Entry entry = set.Get(sound);
            if (entry.clip == null) return;

            int index = (int)sound;
            float now = Time.unscaledTime;
            if (index >= 0 && index < lastUiPlayed.Length)
            {
                if (lastUiPlayed[index] > 0f && now - lastUiPlayed[index] < set.MinInterval) return;
                lastUiPlayed[index] = now;
            }

            AudioSource source = Take(uiSources, ref nextUiIndex);
            source.PlayOneShot(entry.clip, Mathf.Clamp01(entry.volume));
        }

        /// <summary>
        /// 音量のスライダーを動かしたときの試し音。そのスライダーの音量が効くグループで鳴らす。
        /// 全体・SE は UI のグループ（ポーズ中もこもらず、全体と SE の音量に従う）、BGM は BGM のグループ。
        /// </summary>
        public void PlayVolumePreview(AudioChannel channel, AudioClip clip, float volumeScale = 1f)
        {
            if (clip == null) return;

            AudioSource source = channel == AudioChannel.Bgm ? bgmPreviewSource
                : uiSources != null ? Take(uiSources, ref nextUiIndex) : null;
            if (source == null) return;
            source.PlayOneShot(clip, Mathf.Clamp01(volumeScale));
        }

        // ---- スナップショット -----------------------------------------------

        /// <summary>ミキサーの状態を切り替える。ポーズやフロア移動の演出用。</summary>
        public void TransitionTo(AudioSnapshotId id, float seconds = -1f)
        {
            if (config == null) return;

            AudioMixerSnapshot snapshot = config.GetSnapshot(id);
            if (snapshot == null)
            {
                Debug.LogWarning("スナップショットが設定されていない: " + id, this);
                return;
            }

            // 実際に切り替えられたときだけ覚える。未設定のスナップショットを指定されたときに
            // 表示だけ進んでミキサーの実態と食い違うのを避けるため、必ず null チェックの後で。
            CurrentSnapshot = id;
            snapshot.TransitionTo(seconds >= 0f ? seconds : config.SnapshotTransitionSeconds);
        }

        // ---- 組み立て -------------------------------------------------------

        /// <summary>
        /// AudioSource を実行時に組み立てる。プレハブに何十個も並べるより、
        /// 出力先グループの付け間違いが起きない。
        /// </summary>
        private void BuildSources()
        {
            bgmSources = new AudioSource[2];
            for (int i = 0; i < bgmSources.Length; i++)
            {
                bgmSources[i] = CreateSource("BGM " + (i + 1), config.BgmGroup);
                bgmSources[i].loop = true;
                bgmSources[i].volume = 0f;
                bgmSources[i].spatialBlend = 0f;
            }

            seSources = new AudioSource[Mathf.Max(1, seVoiceCount)];
            for (int i = 0; i < seSources.Length; i++)
            {
                seSources[i] = CreateSource("SE " + (i + 1), config.SeGroup);
                seSources[i].loop = false;
                seSources[i].volume = 1f;
                seSources[i].spatialBlend = 0f;
                seSources[i].rolloffMode = AudioRolloffMode.Linear;
                seSources[i].maxDistance = 30f;
            }

            footstepSources = new AudioSource[Mathf.Max(1, footstepVoiceCount)];
            for (int i = 0; i < footstepSources.Length; i++)
            {
                footstepSources[i] = CreateSource("Footstep " + (i + 1), config.SeGroup);
                footstepSources[i].loop = false;
                footstepSources[i].volume = 1f;
                footstepSources[i].spatialBlend = 1f;
                footstepSources[i].rolloffMode = AudioRolloffMode.Linear;
                footstepSources[i].maxDistance = 30f;
            }

            bgmPreviewSource = CreateSource("BGM Preview", config.BgmGroup);
            bgmPreviewSource.loop = false;
            bgmPreviewSource.volume = 1f;
            bgmPreviewSource.spatialBlend = 0f;

            uiSources = new AudioSource[Mathf.Max(1, uiVoiceCount)];
            for (int i = 0; i < uiSources.Length; i++)
            {
                uiSources[i] = CreateSource("UI " + (i + 1), config.UiGroup != null ? config.UiGroup : config.SeGroup);
                uiSources[i].loop = false;
                uiSources[i].volume = 1f;
                uiSources[i].spatialBlend = 0f;
            }
        }

        private AudioSource CreateSource(string sourceName, AudioMixerGroup group)
        {
            var holder = new GameObject(sourceName);
            holder.transform.SetParent(transform, false);

            var source = holder.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.outputAudioMixerGroup = group;
            return source;
        }
    }
}
