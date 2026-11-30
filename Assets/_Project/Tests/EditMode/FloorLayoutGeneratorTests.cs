using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TpsDungeon.Map.Data;
using TpsDungeon.Map.Generation;

namespace TpsDungeon.Map.Tests
{
    public sealed class FloorLayoutGeneratorTests
    {
        private const int SeedSweepCount = 100;

        [Test]
        public void SameSeed_ProducesIdenticalLayout()
        {
            var parameters = FloorGenerationFixture.Params();

            var first = FloorLayoutGenerator.Generate(parameters, 12345);
            var second = FloorLayoutGenerator.Generate(parameters, 12345);

            Assert.AreEqual(first.ComputeSignature(), second.ComputeSignature());
        }

        [Test]
        public void DifferentSeeds_ProduceDifferentLayouts()
        {
            var parameters = FloorGenerationFixture.Params();
            var signatures = new HashSet<string>();

            foreach (int seed in FloorGenerationFixture.Seeds(20))
            {
                signatures.Add(FloorLayoutGenerator.Generate(parameters, seed).ComputeSignature());
            }

            Assert.AreEqual(20, signatures.Count, "異なるシードで同じレイアウトが出ている");
        }

        [Test]
        public void Rooms_StayInsideGridAndNeverOverlap()
        {
            var parameters = FloorGenerationFixture.Params();

            foreach (int seed in FloorGenerationFixture.Seeds(SeedSweepCount))
            {
                var layout = FloorLayoutGenerator.Generate(parameters, seed);

                for (int i = 0; i < layout.Rooms.Count; i++)
                {
                    var bounds = layout.Rooms[i].Bounds;
                    Assert.IsTrue(bounds.X >= 0 && bounds.Y >= 0
                                  && bounds.MaxX < layout.Width && bounds.MaxY < layout.Height,
                        $"seed {seed}: 部屋 {i} {bounds} がフロア外にはみ出している");

                    for (int j = i + 1; j < layout.Rooms.Count; j++)
                    {
                        Assert.IsFalse(bounds.Overlaps(layout.Rooms[j].Bounds),
                            $"seed {seed}: 部屋 {i} と {j} が重なっている");
                    }
                }
            }
        }

        [Test]
        public void RoomCount_LandsInTheConfiguredRange()
        {
            var parameters = FloorGenerationFixture.Params();

            foreach (int seed in FloorGenerationFixture.Seeds(SeedSweepCount))
            {
                var layout = FloorLayoutGenerator.Generate(parameters, seed);
                Assert.That(layout.Rooms.Count,
                    Is.InRange(parameters.MinRoomCount, parameters.MaxRoomCount),
                    $"seed {seed}: 部屋数 {layout.Rooms.Count} が設定した範囲から外れている");
            }
        }

        [Test]
        public void EveryRoom_IsReachableFromTheEntrance()
        {
            var parameters = FloorGenerationFixture.Params();

            foreach (int seed in FloorGenerationFixture.Seeds(SeedSweepCount))
            {
                var layout = FloorLayoutGenerator.Generate(parameters, seed);
                var reachable = FloorLayoutAnalysis.ReachableRooms(layout, layout.EntranceRoom);

                for (int i = 0; i < layout.Rooms.Count; i++)
                {
                    Assert.IsTrue(reachable[i], $"seed {seed}: 部屋 {i} に入口から辿り着けない");
                }
            }
        }

        /// <summary>
        /// 成長パッキングは「木 + 追加ドア」なので、辺の本数は部屋数 - 1 以上、
        /// かつ追加ドアの上限を足した数以下に収まる。ここが崩れたら木構造が壊れている。
        /// </summary>
        [Test]
        public void EdgeCount_StaysBetweenATreeAndTheExtraDoorBudget()
        {
            var parameters = FloorGenerationFixture.Params();

            foreach (int seed in FloorGenerationFixture.Seeds(SeedSweepCount))
            {
                var layout = FloorLayoutGenerator.Generate(parameters, seed);

                Assert.That(layout.Edges.Count,
                    Is.InRange(layout.Rooms.Count - 1, layout.Rooms.Count - 1 + parameters.ExtraDoorCount),
                    $"seed {seed}: ドア {layout.Edges.Count} 枚が部屋 {layout.Rooms.Count} に対して不自然");
            }
        }

        /// <summary>
        /// 1 つの辺は、向かい合った 2 つのソケットをちょうど 1 つずつ消費する。
        /// 部屋 2 つは隣のセル同士なので、辺を挟んで必ず接している。
        /// </summary>
        [Test]
        public void EveryEdge_JoinsTwoRoomsThroughFacingSockets()
        {
            var parameters = FloorGenerationFixture.Params();

            foreach (int seed in FloorGenerationFixture.Seeds(SeedSweepCount))
            {
                var layout = FloorLayoutGenerator.Generate(parameters, seed);

                foreach (var edge in layout.Edges)
                {
                    Assert.IsNotNull(edge.SocketA, $"seed {seed}: 辺 {edge.Index} の A 側ソケットが未記録");
                    Assert.IsNotNull(edge.SocketB, $"seed {seed}: 辺 {edge.Index} の B 側ソケットが未記録");
                    Assert.AreEqual(edge.Index, edge.SocketA.UsedByEdge);
                    Assert.AreEqual(edge.Index, edge.SocketB.UsedByEdge);

                    Assert.AreEqual(edge.SocketA.Facing.Opposite(), edge.SocketB.Facing,
                        $"seed {seed}: 辺 {edge.Index} の 2 つのソケットが向かい合っていない");
                    Assert.AreEqual(edge.SocketB.Cell, edge.SocketA.ExitCell,
                        $"seed {seed}: 辺 {edge.Index} の 2 つのソケットが隣接していない");
                    Assert.AreEqual(edge.SocketA.Cell, edge.SocketB.ExitCell);

                    Assert.IsTrue(layout.Rooms[edge.RoomA].Bounds.Contains(edge.SocketA.Cell),
                        $"seed {seed}: 辺 {edge.Index} の A 側ドアが部屋 {edge.RoomA} の外にある");
                    Assert.IsTrue(layout.Rooms[edge.RoomB].Bounds.Contains(edge.SocketB.Cell),
                        $"seed {seed}: 辺 {edge.Index} の B 側ドアが部屋 {edge.RoomB} の外にある");
                    // 重なっていなくて距離 1 = ちょうど辺を共有している（角だけ触れていれば 2 になる）。
                    Assert.AreEqual(1, GridRect.Distance(layout.Rooms[edge.RoomA].Bounds, layout.Rooms[edge.RoomB].Bounds),
                        $"seed {seed}: 辺 {edge.Index} の 2 部屋が辺を共有していない");
                }
            }
        }

        [Test]
        public void Rooms_NeverExceedTheirMaxDoors()
        {
            var parameters = FloorGenerationFixture.Params();
            parameters.ExtraDoorCount = 10;
            var templates = new List<RoomTemplateData>(parameters.Templates);
            templates[0] = FloorGenerationFixture.Template("Room_1x1", 1, 1, RoomTag.Normal, true, 1.0f, maxDoors: 1);
            templates[1] = FloorGenerationFixture.Template("Room_1x2", 1, 2, RoomTag.Normal, true, 0.8f, maxDoors: 2);
            templates[2] = FloorGenerationFixture.Template("Room_2x2", 2, 2, RoomTag.Normal, true, 0.5f, maxDoors: 3);
            parameters.Templates = templates;

            int deadEnds = 0;
            foreach (int seed in FloorGenerationFixture.Seeds(SeedSweepCount))
            {
                var layout = FloorLayoutGenerator.Generate(parameters, seed);

                foreach (var room in layout.Rooms)
                {
                    if (room.Template.MaxDoors == 0) continue;
                    int doors = room.UsedSockets().Count();
                    Assert.LessOrEqual(doors, room.Template.MaxDoors, $"seed {seed}: {room} のドアが最大数を超えている");
                    if (room.Template.Id == "Room_1x1") deadEnds++;
                }
            }

            Assert.Greater(deadEnds, 0, "ドア 1 枚の部屋が 1 つも出ていない");
        }

        [Test]
        public void DoorCount_MatchesEdgeCountTimesTwo()
        {
            var parameters = FloorGenerationFixture.Params();

            foreach (int seed in FloorGenerationFixture.Seeds(SeedSweepCount))
            {
                var layout = FloorLayoutGenerator.Generate(parameters, seed);

                int doorCount = layout.Rooms.Sum(r => r.UsedSockets().Count());
                Assert.AreEqual(layout.Edges.Count * 2, doorCount, $"seed {seed}: ドア数が辺の本数と合わない");
            }
        }

        [Test]
        public void NoTwoEdges_ConnectTheSameRoomPair()
        {
            var parameters = FloorGenerationFixture.Params();

            foreach (int seed in FloorGenerationFixture.Seeds(SeedSweepCount))
            {
                var layout = FloorLayoutGenerator.Generate(parameters, seed);
                var seen = new HashSet<(int, int)>();

                foreach (var edge in layout.Edges)
                {
                    var key = (System.Math.Min(edge.RoomA, edge.RoomB), System.Math.Max(edge.RoomA, edge.RoomB));
                    Assert.IsTrue(seen.Add(key), $"seed {seed}: 部屋 {key} に 2 枚目のドアが開いている");
                }
            }
        }

        /// <summary>
        /// 生成した辺が、具現化する側（FloorOccupancy）からもドアとして見えているか。
        /// ここが食い違うと、レイアウト上は繋がっているのにシーンでは壁で塞がれる。
        /// </summary>
        [Test]
        public void EveryEdge_IsReportedAsADoorByOccupancy()
        {
            var parameters = FloorGenerationFixture.Params();

            foreach (int seed in FloorGenerationFixture.Seeds(20))
            {
                var layout = FloorLayoutGenerator.Generate(parameters, seed);
                var occupancy = new FloorOccupancy(layout);

                foreach (var edge in layout.Edges)
                {
                    Assert.AreEqual(BoundaryKind.Door, occupancy.BoundaryAt(edge.SocketA.Cell, edge.SocketA.Facing),
                        $"seed {seed}: 辺 {edge.Index} が A 側からドアとして見えていない");
                    Assert.AreEqual(BoundaryKind.Door, occupancy.BoundaryAt(edge.SocketB.Cell, edge.SocketB.Facing),
                        $"seed {seed}: 辺 {edge.Index} が B 側からドアとして見えていない");
                }
            }
        }

        /// <summary>
        /// 使われなかったドア候補はただの壁になる。プレハブに打ったソケットの位置以外に
        /// 勝手にドアが開かないこと、開くと決めた所以外は塞がることの確認。
        /// </summary>
        [Test]
        public void UnusedSockets_StayWalls()
        {
            var parameters = FloorGenerationFixture.Params();

            foreach (int seed in FloorGenerationFixture.Seeds(20))
            {
                var layout = FloorLayoutGenerator.Generate(parameters, seed);
                var occupancy = new FloorOccupancy(layout);

                foreach (var room in layout.Rooms)
                {
                    foreach (var socket in room.Sockets)
                    {
                        if (socket.IsUsed) continue;
                        Assert.AreEqual(BoundaryKind.Wall, occupancy.BoundaryAt(socket.Cell, socket.Facing),
                            $"seed {seed}: 使っていないドア候補 {socket} が壁になっていない");
                    }
                }
            }
        }

        [Test]
        public void StairsAndShop_AreDistinctAndPresent()
        {
            var parameters = FloorGenerationFixture.Params();

            foreach (int seed in FloorGenerationFixture.Seeds(SeedSweepCount))
            {
                var layout = FloorLayoutGenerator.Generate(parameters, seed);

                Assert.GreaterOrEqual(layout.EntranceRoom, 0, $"seed {seed}: 入口が無い");
                Assert.GreaterOrEqual(layout.ExitRoom, 0, $"seed {seed}: 出口が無い");
                Assert.AreEqual(1, layout.Shops.Count, $"seed {seed}: 店が無い");
                Assert.AreEqual(DungeonShopKind.WeaponShop, layout.Shops[0].Kind);

                Assert.AreNotEqual(layout.EntranceRoom, layout.ExitRoom, $"seed {seed}: 階段が同じ部屋にある");
                Assert.AreNotEqual(layout.EntranceRoom, layout.Shops[0].Room);
                Assert.AreNotEqual(layout.ExitRoom, layout.Shops[0].Room);

                Assert.AreEqual(1, layout.Rooms.Count(r => r.Role == RoomRole.Entrance));
                Assert.AreEqual(1, layout.Rooms.Count(r => r.Role == RoomRole.Exit));
                Assert.AreEqual(1, layout.Rooms.Count(r => r.Role == RoomRole.Shop));
            }
        }

        /// <summary>
        /// 役割は、そのためのタグを持つテンプレートに載っているか。
        /// 置けるタグしか quota に積まないので、Stair / Shop のテンプレートがある限り
        /// 専用の部屋が出ないまま普通の部屋へフォールバックすることは無い。
        /// </summary>
        [Test]
        public void SpecialRooms_LandOnTemplatesTaggedForThem()
        {
            var parameters = FloorGenerationFixture.Params();

            foreach (int seed in FloorGenerationFixture.Seeds(SeedSweepCount))
            {
                var layout = FloorLayoutGenerator.Generate(parameters, seed);

                Assert.AreNotEqual(RoomTag.None, layout.RoomAt(layout.EntranceRoom).Template.Tags & RoomTag.Stair,
                    $"seed {seed}: 入口が Stair タグでない部屋に載っている");
                Assert.AreNotEqual(RoomTag.None, layout.RoomAt(layout.ExitRoom).Template.Tags & RoomTag.Stair,
                    $"seed {seed}: 出口が Stair タグでない部屋に載っている");
                Assert.AreNotEqual(RoomTag.None, layout.RoomAt(layout.Shops[0].Room).Template.Tags & RoomTag.Shop,
                    $"seed {seed}: ショップが Shop タグでない部屋に載っている");
            }
        }

        /// <summary>
        /// 第2層のように細長い部屋ばかりの層でも、階段は階段の部屋に載り、登り口がその部屋のドアを向く。
        /// 強制した場所に階段の部屋が収まらないまま成長が終わると、普通の部屋（ショップなど）で代用して
        /// 階段の裏がドアを塞いでいた（seed 356・398 など）。
        /// </summary>
        [Test]
        public void NarrowRoomLineup_StairsStillLandOnStairRoomsFacingTheirDoor()
        {
            var parameters = FloorGenerationFixture.Params();
            parameters.MinRoomCount = 7;
            parameters.MaxRoomCount = 14;
            parameters.WeaponShopChance = 0.5f;
            parameters.ShortcutChance = 0.5f;
            parameters.Templates = new List<RoomTemplateData>
            {
                FloorGenerationFixture.Template("Room_1x2", 1, 2, RoomTag.Normal, true, 8f, 2),
                FloorGenerationFixture.Template("Room_2x4", 2, 4, RoomTag.Normal, true, 2f, 6),
                FloorGenerationFixture.Template("Room_4x8", 4, 8, RoomTag.Normal, true, 0.25f, 8),
                FloorGenerationFixture.Template("Room_Shop", 1, 1, RoomTag.Shop, true, 0.2f),
                new RoomTemplateData("Room_Stair", 1, 1, RoomTag.Stair, true, 0.2f,
                    RoomTemplateFactory.CreateSocketsOnSide(1, 1, Direction.South)),
                new RoomTemplateData("Room_Shortcut", 1, 1, RoomTag.Shortcut, true, 0.2f,
                    RoomTemplateFactory.CreateSocketsOnSide(1, 1, Direction.West)),
            };

            foreach (int seed in FloorGenerationFixture.Seeds(1000))
            {
                var layout = FloorLayoutGenerator.Generate(parameters, seed);
                foreach (int index in new[] { layout.EntranceRoom, layout.ExitRoom })
                {
                    var room = layout.RoomAt(index);
                    Assert.AreNotEqual(RoomTag.None, room.Template.Tags & RoomTag.Stair, $"seed {seed}: 階段が {room} に載っている");
                    var front = Direction.South.RotateCw(room.StairRotation());
                    foreach (var socket in room.UsedSockets())
                    {
                        Assert.AreEqual(front, socket.Facing, $"seed {seed}: {room} のドアが階段の登り口の側に無い");
                    }
                }
            }
        }

        /// <summary>普通の部屋で代用したときも、階段は FeatureCell に一番近いドアの方へ登り口を向ける。</summary>
        [Test]
        public void StairRotation_FacesTheNearestUsedDoor()
        {
            var parameters = FloorGenerationFixture.Params();
            parameters.Templates = parameters.Templates.Where(t => (t.Tags & RoomTag.Stair) == 0).ToList();

            foreach (int seed in FloorGenerationFixture.Seeds(SeedSweepCount))
            {
                var layout = FloorLayoutGenerator.Generate(parameters, seed);
                foreach (int index in new[] { layout.EntranceRoom, layout.ExitRoom })
                {
                    var room = layout.RoomAt(index);
                    var front = Direction.South.RotateCw(room.StairRotation());
                    var nearest = room.UsedSockets()
                        .OrderBy(s => System.Math.Abs(s.Cell.X - room.FeatureCell.X) + System.Math.Abs(s.Cell.Y - room.FeatureCell.Y))
                        .First();
                    Assert.AreEqual(nearest.Facing, front, $"seed {seed}: {room} の階段が一番近いドアを向いていない");
                }
            }
        }

        /// <summary>
        /// 専用テンプレートが無い層でも、役割は必ず別々の部屋に割り当たる。
        /// 階段はマーカーを部屋の中心に置くだけなので、普通の部屋で代用できる。
        /// </summary>
        [Test]
        public void WithoutStairTemplates_SpecialRoomsAreStillAssigned()
        {
            var parameters = FloorGenerationFixture.Params();
            parameters.Templates = parameters.Templates.Where(t => (t.Tags & RoomTag.Stair) == 0).ToList();

            foreach (int seed in FloorGenerationFixture.Seeds(SeedSweepCount))
            {
                var layout = FloorLayoutGenerator.Generate(parameters, seed);

                Assert.GreaterOrEqual(layout.EntranceRoom, 0, $"seed {seed}: 入口が無い");
                Assert.GreaterOrEqual(layout.ExitRoom, 0, $"seed {seed}: 出口が無い");
                Assert.AreEqual(1, layout.Shops.Count, $"seed {seed}: 店が無い");

                Assert.AreNotEqual(layout.EntranceRoom, layout.ExitRoom, $"seed {seed}: 階段が同じ部屋にある");
                Assert.AreNotEqual(layout.EntranceRoom, layout.Shops[0].Room);
                Assert.AreNotEqual(layout.ExitRoom, layout.Shops[0].Room);
            }
        }

        [Test]
        public void ShopChanceZero_LeavesNoShop()
        {
            var parameters = FloorGenerationFixture.Params();
            parameters.WeaponShopChance = 0f;

            foreach (int seed in FloorGenerationFixture.Seeds(20))
            {
                var layout = FloorLayoutGenerator.Generate(parameters, seed);

                Assert.IsEmpty(layout.Shops, $"seed {seed}: 店を作らない設定なのに割り当てられている");
                Assert.IsEmpty(layout.Rooms.Where(r => r.Role == RoomRole.Shop));
            }
        }

        [Test]
        public void ShopChanceHalf_PlacesAShopOnAboutHalfOfTheFloors()
        {
            var parameters = FloorGenerationFixture.Params();
            parameters.WeaponShopChance = 0.5f;

            int shops = 0;
            foreach (int seed in FloorGenerationFixture.Seeds(200))
            {
                if (FloorLayoutGenerator.Generate(parameters, seed).Shops.Count > 0) shops++;
            }
            Assert.That(shops, Is.InRange(70, 130), "確率 0.5 なら半分くらいの階にショップ");
        }

        [Test]
        public void AllShopChancesOne_PlacesThreeShopsInSeparateRooms()
        {
            var parameters = FloorGenerationFixture.Params();
            parameters.BankChance = 1f;
            parameters.GachaChance = 1f;

            foreach (int seed in FloorGenerationFixture.Seeds(SeedSweepCount))
            {
                var layout = FloorLayoutGenerator.Generate(parameters, seed);

                CollectionAssert.AreEqual(
                    new[] { DungeonShopKind.WeaponShop, DungeonShopKind.Bank, DungeonShopKind.Gacha },
                    layout.Shops.Select(s => s.Kind).ToArray(), $"seed {seed}: 3 種とも 1 つずつ");
                var shopRooms = layout.Shops.Select(s => s.Room).ToList();
                Assert.AreEqual(3, shopRooms.Distinct().Count(), $"seed {seed}: 店は別々の部屋");
                CollectionAssert.DoesNotContain(shopRooms, layout.EntranceRoom);
                CollectionAssert.DoesNotContain(shopRooms, layout.ExitRoom);
                Assert.AreEqual(3, layout.Rooms.Count(r => r.Role == RoomRole.Shop));
                foreach (int room in shopRooms) Assert.IsFalse(RoomEnemyRoller.CanHostEnemies(layout.RoomAt(room)), "店の部屋に敵は出ない");
            }
        }

        [Test]
        public void ShopKinds_AreRolledIndependently()
        {
            var parameters = FloorGenerationFixture.Params();
            parameters.WeaponShopChance = 0.5f;
            parameters.BankChance = 0.5f;
            parameters.GachaChance = 0.5f;

            int both = 0, banks = 0;
            foreach (int seed in FloorGenerationFixture.Seeds(200))
            {
                var kinds = FloorLayoutGenerator.Generate(parameters, seed).Shops.Select(s => s.Kind).ToList();
                if (kinds.Contains(DungeonShopKind.Bank)) banks++;
                if (kinds.Contains(DungeonShopKind.WeaponShop) && kinds.Contains(DungeonShopKind.Gacha)) both++;
            }
            Assert.That(banks, Is.InRange(70, 130), "倉庫は半分くらいの階に");
            Assert.That(both, Is.InRange(25, 80), "武器屋とガチャが両方出るのは 4 分の 1 くらい");
        }

        [Test]
        public void ShopsAndShortcut_DoNotShareRooms()
        {
            var parameters = WithShortcutRoom(1f);
            parameters.BankChance = 1f;
            parameters.GachaChance = 1f;

            foreach (int seed in FloorGenerationFixture.Seeds(50))
            {
                var layout = FloorLayoutGenerator.Generate(parameters, seed);
                var shortcut = layout.Rooms.FirstOrDefault(r => r.Role == RoomRole.Shortcut);
                if (shortcut == null) continue;
                CollectionAssert.DoesNotContain(layout.Shops.Select(s => s.Room).ToList(), shortcut.Index, $"seed {seed}");
            }
        }

        private static FloorGenerationParams WithShortcutRoom(float chance)
        {
            var parameters = FloorGenerationFixture.Params();
            var templates = new List<RoomTemplateData>(parameters.Templates)
            {
                new RoomTemplateData("Room_Shortcut", 1, 1, RoomTag.Shortcut, true, 0.2f,
                    RoomTemplateFactory.CreateSocketsOnSide(1, 1, Direction.West)),
            };
            parameters.Templates = templates;
            parameters.ShortcutChance = chance;
            return parameters;
        }

        [Test]
        public void ShortcutChanceOne_PlacesAShortcutRoomOfItsOwn()
        {
            var parameters = WithShortcutRoom(1f);
            int placed = 0;
            foreach (int seed in FloorGenerationFixture.Seeds(50))
            {
                var layout = FloorLayoutGenerator.Generate(parameters, seed);
                var shortcuts = layout.Rooms.Where(r => r.Role == RoomRole.Shortcut).ToList();
                Assert.LessOrEqual(shortcuts.Count, 1, $"seed {seed}: ショートカットの部屋は 1 つまで");
                if (shortcuts.Count == 0) continue;
                placed++;

                var room = shortcuts[0];
                Assert.AreEqual("Room_Shortcut", room.Template.Id, $"seed {seed}: 井戸は専用の部屋に置く");
                Assert.AreEqual(1, room.UsedSockets().Count(), $"seed {seed}: 扉は 1 枚");
                Assert.AreNotEqual(layout.EntranceRoom, room.Index);
                Assert.AreNotEqual(layout.ExitRoom, room.Index);
                CollectionAssert.DoesNotContain(layout.Shops.Select(s => s.Room).ToList(), room.Index);
                Assert.AreEqual(room.FeatureCell, layout.ShortcutCell, $"seed {seed}: 井戸は部屋の真ん中");
                Assert.IsFalse(RoomEnemyRoller.CanHostEnemies(room), "ショートカットの部屋に敵は出ない");
            }
            Assert.Greater(placed, 45, "確率 1 ならほとんどの階に出る（置き場が無かった階だけ出ない）");
        }

        [Test]
        public void ShortcutChanceZero_LeavesNoShortcutRoom()
        {
            var parameters = WithShortcutRoom(0f);
            foreach (int seed in FloorGenerationFixture.Seeds(30))
            {
                var layout = FloorLayoutGenerator.Generate(parameters, seed);
                Assert.IsFalse(layout.ShortcutCell.HasValue, $"seed {seed}: ショートカットを置かない回に井戸の場所がある");
                Assert.IsEmpty(layout.Rooms.Where(r => r.Template.Id == "Room_Shortcut"), $"seed {seed}: 置かない回に専用の部屋が紛れ込んだ");
            }
        }

        [Test]
        public void Chances_AreDeterministicForASeed()
        {
            var parameters = WithShortcutRoom(0.5f);
            parameters.WeaponShopChance = 0.5f;
            parameters.BankChance = 0.5f;
            parameters.GachaChance = 0.5f;
            foreach (int seed in FloorGenerationFixture.Seeds(20))
            {
                Assert.AreEqual(FloorLayoutGenerator.Generate(parameters, seed).ComputeSignature(),
                    FloorLayoutGenerator.Generate(parameters, seed).ComputeSignature());
            }
        }
    }
}
