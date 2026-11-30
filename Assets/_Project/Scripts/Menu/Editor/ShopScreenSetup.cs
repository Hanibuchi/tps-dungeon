using TpsDungeon.Menu.UI;
using TpsDungeon.Player;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace TpsDungeon.Menu.Editor
{
    /// <summary>
    /// パーティーの操作台のプレハブ（Party.prefab）に、地上の店の画面（武器屋・倉庫・ガチャ）を組み込む。
    /// 無ければ作り、あれば参照（PlayerInput・UXML など）だけ入れ直す。手で変えたほかの値には触らない。
    /// </summary>
    public static class ShopScreenSetup
    {
        private const string PartyPrefabPath = "Assets/_Project/Prefabs/Character/Party.prefab";
        private const string PanelSettingsPath = "Assets/_Project/Settings/UI/GamePanelSettings.asset";
        private const string ShopUxmlPath = "Assets/_Project/UI/Menu/Shop.uxml";
        private const string ScreenName = "Shop Screen";

        // インベントリ（5）より上、ポーズ（10）より下。魂の強化の画面と同じ。
        private const float SortingOrder = 8f;

        [MenuItem("Tools/TPS Dungeon/組み込み/店の画面", false, 317)]
        public static void Setup()
        {
            var panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>(PanelSettingsPath);
            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(ShopUxmlPath);
            if (panelSettings == null || uxml == null)
            {
                Debug.LogError($"店の画面の素材が見つからない: {PanelSettingsPath} / {ShopUxmlPath}");
                return;
            }

            GameObject root = PrefabUtility.LoadPrefabContents(PartyPrefabPath);
            try
            {
                var playerInput = root.GetComponent<PlayerInput>();
                if (playerInput == null)
                {
                    Debug.LogError($"{PartyPrefabPath} に PlayerInput が無い");
                    return;
                }

                Transform holder = root.transform.Find(ScreenName);
                bool created = holder == null;
                if (created)
                {
                    holder = new GameObject(ScreenName).transform;
                    holder.SetParent(root.transform, false);
                }

                var document = holder.GetComponent<UIDocument>();
                if (document == null)
                {
                    document = holder.gameObject.AddComponent<UIDocument>();
                    document.sortingOrder = SortingOrder;
                }
                document.panelSettings = panelSettings;
                document.visualTreeAsset = uxml;

                var screen = holder.GetComponent<ShopScreen>();
                if (screen == null) screen = holder.gameObject.AddComponent<ShopScreen>();

                var serialized = new SerializedObject(screen);
                serialized.FindProperty("playerInput").objectReferenceValue = playerInput;
                serialized.FindProperty("controls").objectReferenceValue = root.GetComponent<PlayerControlSettings>();
                serialized.FindProperty("mapToggle").objectReferenceValue = root.GetComponent<PlayerMapToggle>();
                serialized.ApplyModifiedPropertiesWithoutUndo();

                PrefabUtility.SaveAsPrefabAsset(root, PartyPrefabPath);
                Debug.Log($"店の画面を{(created ? "組み込んだ" : "付け直した")}: {PartyPrefabPath}");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }
    }
}
