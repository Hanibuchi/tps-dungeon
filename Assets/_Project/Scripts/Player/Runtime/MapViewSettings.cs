using System;
using UnityEngine;

namespace TpsDungeon.Player
{
    /// <summary>
    /// 地図の見せ方の設定（地図をカメラの向きに回すか）。設定画面（Menu）が変え、HUD の地図（Hud）が読むので、両方から見える Player に置く。
    /// 保存先は PlayerPrefs。既定は回す。
    /// </summary>
    public static class MapViewSettings
    {
        public const string RotateWithCameraKey = "Controls.MapRotateWithCamera";
        public const bool DefaultRotateWithCamera = true;

        private static bool? rotateWithCamera;

        /// <summary>設定が変わった。</summary>
        public static event Action Changed;

        /// <summary>地図をカメラの向きに回す（カメラの前が常に上）。偽なら北が上。</summary>
        public static bool RotateWithCamera
        {
            get
            {
                rotateWithCamera ??= PlayerPrefs.GetInt(RotateWithCameraKey, DefaultRotateWithCamera ? 1 : 0) != 0;
                return rotateWithCamera.Value;
            }
            set
            {
                if (rotateWithCamera == value) return;
                rotateWithCamera = value;
                PlayerPrefs.SetInt(RotateWithCameraKey, value ? 1 : 0);
                Changed?.Invoke();
            }
        }

        /// <summary>保存を消して既定に戻す（デバッグ用）。</summary>
        public static void Clear()
        {
            PlayerPrefs.DeleteKey(RotateWithCameraKey);
            rotateWithCamera = null;
            Changed?.Invoke();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => rotateWithCamera = null;
    }
}
