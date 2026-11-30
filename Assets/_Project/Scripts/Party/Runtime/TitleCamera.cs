using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace TpsDungeon.Party
{
    /// <summary>
    /// タイトル画面の背景のカメラ。差した物（地上の城）を正面の上空から見下ろす。動かない。
    /// - マウスの画面上の位置に合わせて、向きが少しだけずれる（中央からのずれ −1〜1 × 角度）。
    /// - 城より奥を少しぼかす（自前の Global Volume の Depth of Field、Gaussian）。地上ではカメラの post-processing が切れているので、出している間だけ入れる。
    /// - <see cref="Show"/> で優先度の高い CinemachineCamera に切り替え、<see cref="Hide"/> でブレンドせずにパーティーのカメラへ切り替える（暗転の裏で呼ぶ）。
    /// 時間は unscaled で進める。CinemachineCamera と同じ物に付ける。
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(CinemachineCamera))]
    [AddComponentMenu("TPS Dungeon/Title Camera")]
    public sealed class TitleCamera : MonoBehaviour
    {
        [SerializeField, Tooltip("映す物（城）。子の Renderer をまとめた箱の中心を見る。")]
        private Transform target;

        [Header("置き場所")]
        [SerializeField, Tooltip("中心から見てどの向きに置くか（度。0 は +Z 側、180 は -Z 側＝城の門の側）。")]
        private float viewAngle = 180f;

        [SerializeField, Min(1f), Tooltip("中心からの水平の距離（m）。")]
        private float radius = 300f;

        [SerializeField, Tooltip("中心からの高さ（m）。見る点より上に置いて見下ろす。")]
        private float height = 10f;

        [SerializeField, Tooltip("見る点を中心から上下にずらす（m）。城は上半分が雲に包まれているので、根元寄りを見る。")]
        private float lookHeightOffset = -80f;

        [SerializeField, Range(-30f, 30f), Tooltip("見る向きを横へずらす角度（度）。負なら城が画面の右へ寄る（左のメニューと重ならないように）。")]
        private float framingYaw = -10f;

        [SerializeField, Range(10f, 90f), Tooltip("縦の画角（度）。")]
        private float fieldOfView = 40f;

        [Header("マウス")]
        [SerializeField, Range(0f, 20f), Tooltip("マウスが画面の左右の端にあるときに向きがずれる角度（度）。")]
        private float mouseYaw = 4f;

        [SerializeField, Range(0f, 20f), Tooltip("マウスが画面の上下の端にあるときに向きがずれる角度（度）。")]
        private float mousePitch = 2.5f;

        [SerializeField, Min(0.01f), Tooltip("マウスのずれに追いつく速さ（大きいほどきびきび）。")]
        private float mouseFollow = 3f;

        [Header("ぼかし")]
        [SerializeField, Tooltip("城の中心からこれだけ奥（m）からぼかし始める。")]
        private float blurStartBeyond = 40f;

        [SerializeField, Min(0.1f), Tooltip("ぼかし始めから最も強くなるまでの距離（m）。")]
        private float blurFalloff = 120f;

        [SerializeField, Range(0.5f, 1.5f), Tooltip("ぼかしの強さ（Gaussian の Max Radius）。")]
        private float blurRadius = 1f;

        [SerializeField, Tooltip("ぼかしを高い品質にする。")]
        private bool blurHighQuality = true;

        [Header("切り替え")]
        [SerializeField, Tooltip("出しているときの CinemachineCamera の優先度。パーティーのカメラより上に。")]
        private int priority = 50;

        private CinemachineCamera vcam;
        private Volume volume;
        private VolumeProfile profile;
        private DepthOfField dof;
        private Vector3 center;
        private Vector2 mouse;
        private bool shown;
        private UniversalAdditionalCameraData postTarget;
        private bool postPrevious;

        private void Awake()
        {
            vcam = GetComponent<CinemachineCamera>();
            vcam.enabled = false;

            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "Title Blur (generated)";
            profile.hideFlags = HideFlags.DontSave;
            dof = profile.Add<DepthOfField>();
            dof.mode.Override(DepthOfFieldMode.Gaussian);

            var holder = new GameObject("Title Blur Volume");
            holder.transform.SetParent(transform, false);
            volume = holder.AddComponent<Volume>();
            volume.isGlobal = true;
            // 地上・階の Volume や全滅の演出（10）より上に重ねる。
            volume.priority = 20f;
            volume.weight = 0f;
            volume.sharedProfile = profile;
        }

        private void OnDestroy()
        {
            RestorePostProcessing();
            if (profile != null) Destroy(profile);
        }

        /// <summary>このカメラに切り替えてぼかしを入れる。</summary>
        public void Show()
        {
            if (shown) return;
            shown = true;
            center = TargetCenter();
            mouse = MouseOffset();

            vcam.Lens.FieldOfView = fieldOfView;
            vcam.Priority = priority;
            vcam.enabled = true;
            Place();
            CutAll();

            volume.weight = 1f;
            EnablePostProcessing();
        }

        /// <summary>このカメラを外し、ブレンドせずにパーティーのカメラへ切り替える。ぼかしも消す。</summary>
        public void Hide()
        {
            if (!shown) return;
            shown = false;
            vcam.enabled = false;
            CutAll();
            volume.weight = 0f;
            RestorePostProcessing();
        }

        private void LateUpdate()
        {
            if (!shown) return;
            float k = 1f - Mathf.Exp(-mouseFollow * Time.unscaledDeltaTime);
            mouse = Vector2.Lerp(mouse, MouseOffset(), k);
            Place();
        }

        /// <summary>中心の正面の上空に置き、中心（とマウスのずれ）の方を向かせる。ぼかしの距離も合わせる。</summary>
        private void Place()
        {
            float rad = viewAngle * Mathf.Deg2Rad;
            Vector3 position = center + new Vector3(Mathf.Sin(rad) * radius, height, Mathf.Cos(rad) * radius);
            Vector3 lookAt = center + Vector3.up * lookHeightOffset;
            Quaternion look = Quaternion.LookRotation(lookAt - position, Vector3.up);
            Quaternion sway = Quaternion.Euler(-mouse.y * mousePitch, framingYaw + mouse.x * mouseYaw, 0f);
            transform.SetPositionAndRotation(position, look * sway);

            float distance = Vector3.Distance(position, lookAt);
            dof.gaussianStart.Override(distance + blurStartBeyond);
            dof.gaussianEnd.Override(distance + blurStartBeyond + blurFalloff);
            dof.gaussianMaxRadius.Override(blurRadius);
            dof.highQualitySampling.Override(blurHighQuality);
        }

        /// <summary>次のフレームはブレンドせずに今の一番のカメラへ切り替える。</summary>
        private static void CutAll()
        {
            foreach (CinemachineBrain brain in FindObjectsByType<CinemachineBrain>(FindObjectsSortMode.None)) brain.ResetState();
        }

        /// <summary>マウスの画面上の位置の、中央からのずれ（−1〜1）。マウスが無ければ 0。</summary>
        private static Vector2 MouseOffset()
        {
            Mouse device = Mouse.current;
            if (device == null || Screen.width <= 0 || Screen.height <= 0) return Vector2.zero;
            Vector2 p = device.position.ReadValue();
            return new Vector2(Mathf.Clamp(p.x / Screen.width * 2f - 1f, -1f, 1f), Mathf.Clamp(p.y / Screen.height * 2f - 1f, -1f, 1f));
        }

        private Vector3 TargetCenter()
        {
            if (target == null) return transform.position;
            Renderer[] renderers = target.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return target.position;
            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
            return bounds.center;
        }

        private void EnablePostProcessing()
        {
            if (postTarget != null) return;
            Camera main = Camera.main;
            if (main == null) return;
            postTarget = main.GetUniversalAdditionalCameraData();
            postPrevious = postTarget.renderPostProcessing;
            postTarget.renderPostProcessing = true;
        }

        private void RestorePostProcessing()
        {
            if (postTarget != null) postTarget.renderPostProcessing = postPrevious;
            postTarget = null;
        }
    }
}
