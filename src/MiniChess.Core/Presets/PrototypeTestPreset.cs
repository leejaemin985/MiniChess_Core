using System.Collections.Generic;
using System.Linq;
using MiniChess.Core.Capture;
using MiniChess.Core.Characters;
using MiniChess.Core.Characters.Pieces;
using MiniChess.Core.Common;
using MiniChess.Core.Data;
using MiniChess.Core.Skills;
using MiniChess.Core.Statuses.Library;
using MiniChess.Core.Tokens;

namespace MiniChess.Core.Presets
{
    /// <summary>
    /// 플레이 테스트용 프리셋. 확정 밸런스가 아니다.
    /// 규칙, 맵, 캐릭터 능력치, 스킬 수치의 실제 값은 여기에만 둔다.
    /// 값의 근거와 확정 여부는 저장소 루트의 GAME_DESIGN.md 에 기록한다. 값을 바꾸면 그 문서도 함께 갱신한다.
    /// </summary>
    public static class PrototypeTestPreset
    {
        public static GameRuleData CreateRules()
        {
            return new GameRuleData
            {
                // 플레이 테스트용 AP. 근거와 바꾼 기록은 GAME_DESIGN.md 2장과 부록 A.
                Ap = new ApRuleData
                {
                    MaxAp = 14,
                    StartAp = 8,
                    TurnRecoveryAp = 10,
                    CarryOver = true,
                    // 선공 보정: 후공 시작 AP 에 한 번 더하는 값. 값은 여기에만 둔다.
                    // 바꾸면 GAME_DESIGN.md "선공 보정"의 현재 값(1장)과 조정 기록(부록 A)도 함께 고친다.
                    SecondPlayerStartBonus = 4,
                },
                ActionCost = new ActionCostData
                {
                    MoveCostPerCell = 1,
                    BasicAttackCost = 2,
                },
                Match = new MatchRuleData
                {
                    UnitsPerTeam = 4,
                    FirstTeam = Team.Player1,
                    // 전체 턴 번호 기준.
                    MaxTurns = 200,
                },
                Capture = new CaptureRuleData
                {
                    RequiredTurnStartCount = 2,
                    ActiveFromStart = true,
                    // 기본 공격 화상 보상(BasicAttackStatusReward)은 꺼 두고 보호막 보상만 준다.
                    RewardPool = new List<CaptureReward>
                    {
                        new ShieldReward(amount: 4, regenerate: true),
                    },
                },
                Fatigue = new FatigueRuleData { StartRound = 8, InitialDamage = 2, DamageIncreasePerRound = 2 },
                // 값을 바꾸면 GAME_DESIGN.md "토큰"(7장)도 함께 고친다.
                Token = new TokenRuleData
                {
                    StartRound = 3,
                    PeriodRounds = 2,
                    Sequence = new List<TokenKind> { TokenKind.Heal, TokenKind.Ap },
                    ApAmount = 4,
                    HealAmount = 6,
                },
                Spell = CreateSpellRules(),
            };
        }

        /// <summary>스펠 규칙과 수치. 근거는 GAME_DESIGN.md 11장.</summary>
        public static SpellRuleData CreateSpellRules()
        {
            // 스펠은 AP 를 쓰지 않는다. 사용은 해금 라운드와 쿨타임으로만 제한한다.
            const int apCost = 0;

            return new SpellRuleData
            {
                UnlockRound = 3,
                CooldownTurns = 5,
                Stun = new StunSpellData { ApCost = apCost, TargetTurns = 1 },
                Endure = new EndureSpellData { ApCost = apCost, MinHp = 1 },
                Recover = new RecoverSpellData { ApCost = apCost, Heal = 12 },
                Teleport = new TeleportSpellData { ApCost = apCost },
                FocusMark = new FocusMarkSpellData { ApCost = apCost, BonusDamage = 3 },
                Phalanx = new PhalanxSpellData { ApCost = apCost, Shield = 4 },
            };
        }

        /// <summary>
        /// 테스트 맵. 벽은 점령 칸의 대각선 네 칸과 오른쪽 가장자리 가운데 한 칸이다.
        /// 클라이언트 맵 씬의 벽 칸 등록(MapSceneSettings)과 같아야 경기를 시작할 수 있다.
        /// </summary>
        public static MapData CreateTestMap()
        {
            return new MapData
            {
                Name = "TestMap_7x7",
                Rows = new[]
                {
                    "2222222",
                    "2222222",
                    "..#.#..",
                    "...C..#",
                    "..#.#..",
                    "1111111",
                    "1111111",
                },
            };
        }

        /// <summary>모든 캐릭터의 능력치. 근거는 GAME_DESIGN.md 8장.</summary>
        public static List<CharacterDefinition> CreateCharacters()
        {
            // 공격(기본 공격 피해)은 사거리 등급으로 정한다: 사거리 1 은 6, 2 는 5, 3 은 4. 수호형(원예부, 사슬 수호기사, 이단심판관)만 4.
            var temporaryStats = new Dictionary<string, (int Hp, int Attack, int Range)>
            {
                { ScythePiece.PieceId,     (28, 6, 1) },
                { MortarPiece.PieceId,     (26, 4, 3) },
                { GardenerPiece.PieceId,   (40, 4, 1) },
                { WarriorPiece.PieceId,    (32, 6, 1) },
                { ArcherPiece.PieceId,     (24, 4, 3) },
                { ChemistPiece.PieceId,    (26, 5, 2) },
                { FlamePiece.PieceId,      (26, 5, 2) },
                { SeamstressPiece.PieceId, (26, 5, 2) },
                { ChainGuardPiece.PieceId, (38, 4, 1) },
                { AssassinPiece.PieceId,   (26, 6, 1) },
                { SculptorPiece.PieceId,   (26, 5, 2) },
                { InquisitorPiece.PieceId, (36, 4, 1) },
            };

            return PieceModules.CreateDefinitions()
                .Select(definition =>
                {
                    (int hp, int attack, int range) = temporaryStats[definition.Id];
                    definition.MaxHp = hp;
                    definition.Attack = attack;
                    definition.AttackRange = range;
                    return definition;
                })
                .ToList();
        }

        /// <summary>프리셋 스킬 수치로 만든 스킬 목록.</summary>
        public static SkillCatalog CreateSkills()
        {
            return PieceModules.CreateSkillCatalog(CreateSkillTuning());
        }

        /// <summary>스킬 수치. 근거는 GAME_DESIGN.md 8장.</summary>
        public static SkillTuning CreateSkillTuning()
        {
            var t = new SkillTuning();

            t.Root.BlocksExternalMoves = false;

            t.Warrior.Smash.ApCost = 3;
            t.Warrior.Smash.Range = 1;
            t.Warrior.Smash.Damage = 10;

            t.Warrior.Dash.ApCost = 3;
            t.Warrior.Dash.Range = 3;
            t.Warrior.Dash.Damage = 6;

            t.Archer.AimedShot.ApCost = 3;
            t.Archer.AimedShot.Range = 5;
            t.Archer.AimedShot.Damage = 6;

            t.Flame.FlameZone.ApCost = 5;
            t.Flame.FlameZone.Range = 3;
            t.Flame.FlameZone.Area.Shape = new[]
            {
                ".#.",
                "#@#",
                ".#.",
            };
            t.Flame.FlameZone.ImpactDamage = 4;
            t.Flame.FlameZone.Damage = 6;
            t.Flame.FlameZone.Lifetime = 2;
            t.Flame.FlameZone.MaxActive = 2;

            t.Flame.CompressedShell.ApCost = 3;
            t.Flame.CompressedShell.Range = 3;
            t.Flame.CompressedShell.ImpactDamage = 5;
            t.Flame.CompressedShell.BurnDamage = 2;
            t.Flame.CompressedShell.BurnTriggers = 2;

            t.Chemist.RootTrap.ApCost = 3;
            t.Chemist.RootTrap.Range = 3;
            t.Chemist.RootTrap.Damage = 8;
            t.Chemist.RootTrap.RootTurns = 1;
            t.Chemist.RootTrap.MaxActive = 3;
            t.Chemist.RootTrap.Lifetime = 3;
            t.Chemist.RootTrap.SingleUse = true;

            t.Chemist.PoisonGas.ApCost = 3;
            t.Chemist.PoisonGas.Range = 3;
            t.Chemist.PoisonGas.Area.Shape = new[]
            {
                "##",
                "@#",
            };
            t.Chemist.PoisonGas.PoisonDamage = 4;
            t.Chemist.PoisonGas.PoisonTurns = 2;
            t.Chemist.PoisonGas.Lifetime = 2;
            t.Chemist.PoisonGas.MaxActive = 2;

            t.ChainGuard.Guard.ApCost = 3;
            t.ChainGuard.Guard.Range = 2;
            t.ChainGuard.Guard.MaxDistance = 2;
            t.ChainGuard.Guard.DamageReduction = 2;

            t.ChainGuard.ChainBind.ApCost = 3;
            t.ChainGuard.ChainBind.Range = 2;
            t.ChainGuard.ChainBind.Damage = 0;
            t.ChainGuard.ChainBind.RootTurns = 1;

            t.Gardener.HealingMeadow.ApCost = 4;
            t.Gardener.HealingMeadow.Range = 2;
            t.Gardener.HealingMeadow.Area.Shape = new[]
            {
                "###",
                "#@#",
                "###",
            };
            t.Gardener.HealingMeadow.Heal = 4;
            t.Gardener.HealingMeadow.Lifetime = 2;
            t.Gardener.HealingMeadow.MaxActive = 1;

            t.Gardener.SingleShield.ApCost = 3;
            t.Gardener.SingleShield.Range = 2;
            t.Gardener.SingleShield.Amount = 6;

            t.Mortar.Bombard.ApCost = 4;
            t.Mortar.Bombard.InstalledApCost = 3;
            t.Mortar.Bombard.Range = 4;
            t.Mortar.Bombard.Area.Shape = new[]
            {
                ".#.",
                "#@#",
                ".#.",
            };
            t.Mortar.Bombard.Damage = 10;
            t.Mortar.Bombard.MaxActive = 1;
            t.Mortar.Bombard.InstallShieldAmount = 4;

            t.Mortar.Uninstall.ApCost = 2;

            t.Mortar.ShockShell.ApCost = 3;
            t.Mortar.ShockShell.Range = 3;
            t.Mortar.ShockShell.Damage = 4;
            t.Mortar.ShockShell.PushCells = 2;
            t.Mortar.ShockShell.LimitCells = 2;
            t.Mortar.ShockShell.LimitTurns = 1;

            t.Scythe.Slash.ApCost = 3;
            t.Scythe.Slash.Range = 2;
            t.Scythe.Slash.Area.Shape = new[] { "#@##" };
            t.Scythe.Slash.Damage = 6;

            t.Scythe.ShadowClone.ApCost = 3;
            t.Scythe.ShadowClone.Range = 1;
            t.Scythe.ShadowClone.CloneHp = 8;
            t.Scythe.ShadowClone.CloneAttackRange = 1;
            t.Scythe.ShadowClone.MarkBonusDamage = 5;
            t.Scythe.CloneSwap.ApCost = 1;
            t.Scythe.CloneBlink.ApCost = 1;
            t.Scythe.CloneBlink.Range = 4;

            t.Seamstress.Warp.ApCost = 2;
            t.Seamstress.Warp.Range = 3;

            t.Seamstress.Obstacle.ApCost = 3;
            t.Seamstress.Obstacle.Range = 3;
            t.Seamstress.Obstacle.Area.Shape = new[] { "@#" };
            t.Seamstress.Obstacle.Hp = 8;
            t.Seamstress.Obstacle.Lifetime = 2;
            t.Seamstress.Obstacle.MaxActive = 3;

            t.Assassin.Shuriken.ApCost = 2;
            t.Assassin.Shuriken.Range = 3;
            t.Assassin.Shuriken.Damage = 4;
            t.Assassin.Shuriken.RetreatCells = 1;
            t.Assassin.ChainSlash.ApCost = 4;
            t.Assassin.ChainSlash.Range = 3;
            t.Assassin.ChainSlash.ChainRange = 2;
            t.Assassin.ChainSlash.MaxTargets = 2;
            t.Assassin.ChainSlash.SingleDamage = 10;
            t.Assassin.ChainSlash.MultiDamage = 6;

            t.Sculptor.Seal.ApCost = 4;
            t.Sculptor.Seal.Range = 3;
            t.Sculptor.Correction.ApCost = 2;
            t.Sculptor.Correction.Range = 3;
            t.Sculptor.Correction.Damage = 4;
            t.Sculptor.Correction.PushCells = 2;

            t.Inquisitor.Purify.ApCost = 3;
            t.Inquisitor.Purify.Range = 2;
            t.Inquisitor.Judgment.ApCost = 3;
            t.Inquisitor.Judgment.Range = 1;
            t.Inquisitor.Judgment.Damage = 8;
            t.Inquisitor.Judgment.PushCells = 2;

            t.Archer.Bola.ApCost = 3;
            t.Archer.Bola.Range = 3;
            t.Archer.Bola.Damage = 2;
            t.Archer.Bola.MaxCells = 1;
            t.Archer.Bola.TargetTurns = 1;

            return t;
        }

        /// <summary>QuickBattleFactory 에서 양 팀이 쓰는 4인 구성.</summary>
        public static string[] CreateStartingLineup()
        {
            return new[]
            {
                WarriorPiece.PieceId,
                ArcherPiece.PieceId,
                GardenerPiece.PieceId,
                ScythePiece.PieceId,
            };
        }
    }
}
