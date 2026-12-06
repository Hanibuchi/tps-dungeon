using UnityEngine;
using UnityEngine.Rendering;
using TpsDungeon.Map.Generation;

namespace TpsDungeon.Map.Authoring
{
    /// <summary>階の間取りの作り方。</summary>
    public enum FloorLayoutShape
    {
        /// <summary>部屋を成長させて毎回違う形に作る（普通の階）。</summary>
        Random = 0,
        /// <summary>ボス階の間取り。設計図（bossBlueprint。Settings/Tables/BossFloors.md の層の分）のとおりに組む。BossFloorLayout を見る。</summary>
        Boss = 1,
    }

    /// <summary>
    /// 1 つの階の生成設定。階ごとに 1 つ作り、その階のシーンの FloorBootstrap から参照する。
    /// 上の層ほど広くする、といった層ごとの差はこのアセットの値で表現する。
    /// </summary>
    [CreateAssetMenu(fileName = "FloorConfig", menuName = "TPS Dungeon/Floor Config")]
    public sealed class FloorConfig : ScriptableObject
    {
        [Header("間取り")]
        [Tooltip("Random は毎回違う形、Boss は設計図（bossBlueprint）のとおりの間取り（部屋数・接続の値は使わない）。")]
        public FloorLayoutShape layoutShape = FloorLayoutShape.Random;

        [Tooltip("ボス階の設計図（地図と扉・敵の行）。Settings/Tables/BossFloors.md を取り込むと、その層の分が入る。ここは直接直さず、設計図のファイルを直すこと。")]
        [TextArea(6, 20)]
        public string bossBlueprint;

        [Tooltip("ボス階のボス（ボス部屋に出す敵のプレハブ）。Settings/Tables/Bosses.csv を取り込むと入る。ボス階でなければ使わない。")]
        public GameObject boss;

        [Tooltip("この階に着いたら流す曲。Settings/Tables/Floors.csv の bgm 列を取り込むと入る（その層のランダムな階とボス階の両方）。空なら曲を変えない。")]
        public AudioClip bgm;

        [Range(0f, 1f), Tooltip("この階の曲の音量。Settings/Tables/Floors.csv の bgm_volume 列を取り込むと入る。")]
        public float bgmVolume = 1f;

        [Tooltip("ボス部屋の扉を開けてから、ボスを倒すまで流す曲。Settings/Tables/Bosses.csv の bgm 列を取り込むと入る。空なら曲を変えない。")]
        public AudioClip bossBgm;

        [Range(0f, 1f), Tooltip("ボスの曲の音量。Settings/Tables/Bosses.csv の bgm_volume 列を取り込むと入る。")]
        public float bossBgmVolume = 1f;

        [Header("グリッド")]
        [Min(16), Tooltip("フロア全体の横幅（セル数）。部屋はこの範囲からはみ出さない。余裕があるほど広がった形になる。")]
        public int widthInCells = 64;
        [Min(16), Tooltip("フロア全体の奥行き（セル数）。")]
        public int heightInCells = 64;
        [Min(0.5f), Tooltip("1 セルの一辺（メートル）。部屋テンプレートの cellSize と揃えること。")]
        public float cellSize = 3f;

        [Header("部屋")]
        [Tooltip("この階で使う部屋テンプレートの一覧。層ごとに差し替えてテーマを変える。")]
        public RoomTemplateCatalog roomCatalog;
        [Min(3), Tooltip("1 フロアの部屋数の下限。ここに届かなかったら別の形で作り直す。")]
        public int minRoomCount = 10;
        [Min(3), Tooltip("1 フロアの部屋数の上限。実際の部屋数はこの範囲からシードごとに決まる。")]
        public int maxRoomCount = 20;
        [Min(1), Tooltip("部屋数が下限に届かないときに最初から作り直す回数の上限。")]
        public int maxPackAttempts = 6;
        [Min(0), Tooltip("最初の部屋をフロア中心からずらす最大セル数。0 なら必ず中心から生える。")]
        public int startJitter = 4;
        [Range(0f, 1f), Tooltip("この階に武器屋の部屋を置く確率（階を作るたびに引く。店は種類ごとに独立に引く）。Settings/Tables/Floors.csv の weapon_shop_chance 列で層ごとに設定する。")]
        public float weaponShopChance = 0.35f;
        [Range(0f, 1f), Tooltip("倉庫を開放してあるとき、この階に倉庫兼銀行の部屋を置く確率。Floors.csv の bank_chance 列。")]
        public float bankChance = 0.2f;
        [Range(0f, 1f), Tooltip("この階にガチャの部屋を置く確率。Floors.csv の gacha_chance 列。")]
        public float gachaChance = 0.25f;
        [Range(0f, 1f), Tooltip("この層のショートカットを解放してあるとき、この階にショートカット（井戸）の部屋を置く確率。Floors.csv の shortcut_chance 列。")]
        public float shortcutChance = 0.5f;

        [Header("接続")]
        [Min(0), Tooltip("行き止まりを減らすために追加で開けるドアの本数の上限。ドア候補がたまたま向かい合った所にしか開かないので、必ずこの本数になるわけではない。")]
        public int extraDoorCount = 2;

        [Header("高さ")]
        [Min(2f), Tooltip("壁の高さ（メートル）。天井はこの高さに張り、ドアの枠はこの高さに伸びる。Settings/Tables/Floors.csv の wall_height 列で層ごとに設定する（取り込むとランダムな階とボス階の両方に入り、壁・窓・ドア・階段が作り直される）。ここで直したら「壁・床・天井のパーツを生成」を回すこと。")]
        public float wallHeight = 5f;
        [Min(0f), Tooltip("この階の床が地面からどれだけ高いか（メートル）。高い建物の上の階なら大きくする。窓の外の景色はこの分だけ下に置き、部屋の下には地面まで土台を置く。Settings/Tables/Floors.csv の elevation 列で層ごとに設定する（取り込むとここと土台が書き換わる）。CSV で変えると、窓の外の景色ともや・地上の塔も合わせ直される（FloorElevationSync）。ここで直に変えたときは合わせ直されない。")]
        public float elevation = 40f;

        [Header("共通パーツ")]
        [Tooltip("セル 1 つ分の壁。ローカル原点が壁の下端の中心で、+Z 側が部屋の外を向く。幅 cellSize・高さ wallHeight の実寸で作る（FloorBuilder はスケールしない）。")]
        public GameObject wallPrefab;
        [Tooltip("セル 1 つ分の窓付きの壁。外に面した壁にだけ使う。向きと大きさは壁と同じ。未設定なら窓を開けない。")]
        public GameObject windowWallPrefab;
        [Range(0f, 1f), Tooltip("外に面した壁 1 枚ごとに、窓付きの壁にする確率。")]
        public float windowChance = 0.35f;
        [Tooltip("セル 1 つ分の天井。ローカル原点が下面の中心で、cellSize 四方の実寸で作る。未設定なら天井を張らない。")]
        public GameObject ceilingPrefab;
        [Tooltip("セル 1 つ分の土台（建物の下の部分）。ローカル原点が上面の中心で、cellSize 四方・深さ elevation（＋少し）の実寸で作る。未設定か elevation が 0 なら置かない。")]
        public GameObject foundationPrefab;
        [Tooltip("セル 1 つ分のドア。向きは壁と同じ規約。")]
        public GameObject doorPrefab;
        [Tooltip("上の階へ続く上り階段。出口の部屋の FeatureCell の中心に 1 つ置かれる。FloorFeature を持てば、そのセルの天井などを置き換えられる。")]
        public GameObject stairUpPrefab;
        [Tooltip("下の階へ続く下り階段。入口の部屋（パーティーが着く部屋）の FeatureCell の中心に 1 つ置かれる。子の SceneGate に FloorBootstrap が行き先を入れる。")]
        public GameObject stairDownPrefab;
        [Tooltip("ダンジョンの武器屋（机に品・店主）。武器屋の部屋の中央に置かれ、正面（ローカル -Z）を部屋のドアへ向ける。")]
        public GameObject weaponShopPrefab;
        [Tooltip("ダンジョンの倉庫兼銀行（倉庫の箱・金庫）。置き方は武器屋と同じ。")]
        public GameObject bankPrefab;
        [Tooltip("ダンジョンのガチャ（宝箱の台 1 つ）。置き方は武器屋と同じ。")]
        public GameObject gachaPrefab;
        [Tooltip("大扉（両開き）。ボス部屋の入口など、レイアウトが大扉にした辺に普通のドアの代わりに置く。向きと大きさは壁と同じ。未設定なら普通のドア。")]
        public GameObject grandDoorPrefab;
        [Tooltip("ショートカットの井戸。ボス階のショートカットの部屋の中央に置く（子に ShortcutPoint を持つ）。")]
        public GameObject shortcutMarkerPrefab;

        [Header("置き物")]
        [Tooltip("部屋に置く物（松明・柱・机・小物・木箱・宝箱）のプレハブの一覧。未設定なら何も置かない。")]
        public RoomPropSet propSet;
        [Min(0f), Tooltip("普通の部屋のセル 1 つあたりの木箱の数の平均。Settings/Tables/Floors.csv の crates_per_cell 列で層ごとに設定する。")]
        public float cratesPerCell = 0.5f;
        [Range(0f, 1f), Tooltip("普通の部屋 1 つに宝箱を 1 つ置く確率。Settings/Tables/Floors.csv の chest_chance 列で層ごとに設定する。")]
        public float chestChance = 0.2f;
        [Tooltip("木箱・宝箱から武器が出たときのランク（E・D・C・B・A・S の順）の重み。Settings/Tables/BreakableWeaponRanks.csv で層ごとに設定する。")]
        public float[] boxWeaponRanks = { 1f, 0f, 0f, 0f, 0f, 0f };

        [Header("光と色")]
        [Tooltip("この階の光と色（重ねる Volume の色・彩度・周りの暗さ、Play 中の環境光、松明の光）。Settings/Tables/FloorMoods.csv で層ごとに設定する（取り込むとランダムな階とボス階の両方に入る）。")]
        public FloorMood mood = FloorMood.Default;

        [Header("見た目")]
        [Tooltip("壁・天井・ドア・階段の素材。層ごとに差し替えて見た目を変える。共通パーツはこれで作るので、変えたら「壁・床・天井のパーツを生成」を回すこと。")]
        public FloorTheme theme;
        [Tooltip("階の明るさ・色味（天井で日の光が遮られる室内を持ち上げるなど）。生成のたびに Global Volume として置く。未設定なら置かない。")]
        public VolumeProfile volumeProfile;

        /// <param name="shortcutUnlocked">この層のショートカットを解放してあるか。解放していなければショートカットの部屋は出さない。</param>
        /// <param name="bankUnlocked">倉庫を開放してあるか。開放していなければ倉庫兼銀行の部屋は出さない。</param>
        public FloorGenerationParams BuildParams(bool shortcutUnlocked = false, bool bankUnlocked = false)
        {
            var parameters = new FloorGenerationParams
            {
                Width = widthInCells,
                Height = heightInCells,
                MinRoomCount = minRoomCount,
                MaxRoomCount = maxRoomCount,
                MaxPackAttempts = maxPackAttempts,
                StartJitter = startJitter,
                ExtraDoorCount = extraDoorCount,
                WeaponShopChance = weaponShopChance,
                BankChance = bankUnlocked ? bankChance : 0f,
                GachaChance = gachaChance,
                ShortcutChance = shortcutUnlocked ? shortcutChance : 0f,
                Templates = roomCatalog != null
                    ? roomCatalog.BuildTemplateData()
                    : new System.Collections.Generic.List<Data.RoomTemplateData>(),
            };
            return parameters;
        }

        /// <summary>テンプレート ID から部屋の Prefab を引く。</summary>
        public GameObject RoomPrefabFor(string templateId) => roomCatalog != null ? roomCatalog.PrefabFor(templateId) : null;

        /// <summary>ボス階を設計図（bossBlueprint）のとおりに組む。部屋のテンプレートはカタログから ID で引く。設計図が読めなければ例外。</summary>
        public Data.FloorLayout GenerateBossLayout(int seed)
        {
            var errors = new System.Collections.Generic.List<string>();
            var blueprint = Data.BossFloorBlueprint.Parse(bossBlueprint, errors);
            if (errors.Count > 0) throw new System.ArgumentException($"{name} のボス階の設計図が読めない: {string.Join(" / ", errors)}");

            var templates = new System.Collections.Generic.Dictionary<string, Data.RoomTemplateData>();
            if (roomCatalog != null)
            {
                foreach (var data in roomCatalog.BuildTemplateData()) templates[data.Id] = data;
            }
            return BossFloorLayout.Generate(blueprint, id => templates.TryGetValue(id, out var t) ? t : null, widthInCells, heightInCells, seed);
        }

#if UNITY_EDITOR
        /// <summary>古いアセットを開いたときや手入力で範囲が逆転したときに、生成器が例外を投げないよう均す。</summary>
        private void OnValidate()
        {
            minRoomCount = Mathf.Max(FloorGenerationParams.MinimumRoomCount(shortcutChance, weaponShopChance, bankChance, gachaChance), minRoomCount);
            maxRoomCount = Mathf.Max(minRoomCount, maxRoomCount);
        }
#endif
    }
}
