using MiniChess.Core.Actions;
using MiniChess.Core.Common;
using MiniChess.Core.Controller;
using MiniChess.Core.Data;
using MiniChess.Core.Presets;
using MiniChess.Core.Setup;
using MiniChess.Core.Skills.Areas;
using MiniChess.Core.Spells;
using MiniChess.Core.State;
using MiniChess.Protocol;

namespace MiniChess.Core.Tests.Support
{
    /// <summary>프리셋 경기를 무작위 행동으로 진행하는 도구. 경기 전체에 걸친 일관성 검사(복사, 복원)에 쓴다.</summary>
    public static class RandomPlay
    {
        public sealed class FixedRandom : IRandomSource
        {
            public int Next(int maxExclusive) => 0;
        }

        /// <summary>CreateGame 의 경기와 같은 규칙/맵/캐릭터/스킬(복원용).</summary>
        public static GameConfig CreateConfig()
        {
            return new GameConfig
            {
                Rules = PrototypeTestPreset.CreateRules(),
                Map = PrototypeTestPreset.CreateTestMap(),
                Characters = PrototypeTestPreset.CreateCharacters(),
                Skills = PrototypeTestPreset.CreateSkills(),
            };
        }

        /// <summary>시드마다 다른 캐릭터 조합과 스펠(모두 돌아가며 나온다)의 프리셋 경기. 무작위 값은 고정한다. balance 가 있으면 프리셋 대신 그 수치를 쓴다.</summary>
        public static GameController CreateGame(int seed, GameBalance balance = null)
        {
            GameRuleData rules = balance?.CreateRules() ?? PrototypeTestPreset.CreateRules();
            List<CharacterDefinition> characters = balance?.CreateCharacters() ?? PrototypeTestPreset.CreateCharacters();
            int count = rules.Match.UnitsPerTeam;
            List<string> Lineup(int offset) => Enumerable.Range(0, count).Select(i => characters[(offset + i) % characters.Count].Id).ToList();

            IReadOnlyList<SpellDefinition> spells = SpellCatalog.Create(rules.Spell).All;
            string Spell(int offset) => spells[(seed + offset) % spells.Count].Id;

            GameController game = QuickBattleFactory.Create(
                rules, PrototypeTestPreset.CreateTestMap(), characters, Lineup(seed * count), Lineup(seed * count + count), balance?.CreateSkills() ?? PrototypeTestPreset.CreateSkills(),
                Spell(0), Spell(1));
            game.State.Random = new FixedRandom();
            return game;
        }

        /// <summary>어느 경기에든 같은 요청으로 다시 낼 수 있는 행동 하나.</summary>
        public sealed record Step(string Kind, Team Team, int UnitId = 0, Position Cell = default, int TargetId = 0,
            string SkillId = null, IReadOnlyList<Position> Targets = null, AreaRotation Rotation = AreaRotation.R0)
        {
            public bool Apply(GameController game)
            {
                switch (Kind)
                {
                    case "Move": return game.Move(new MoveRequest(Team, UnitId, Cell)).Success;
                    case "Attack": return game.Attack(new AttackRequest(Team, UnitId, TargetId)).Success;
                    case "Obstacle": return game.AttackObstacle(new AttackObstacleRequest(Team, UnitId, Cell)).Success;
                    case "Skill": return game.UseSkill(new UseSkillRequest(Team, UnitId, SkillId, Targets, Rotation)).Success;
                    case "Spell": return game.CastSpell(new CastSpellRequest(Team, Targets)).Success;
                    default: return game.EndTurn(new EndTurnRequest(Team)).Success;
                }
            }
        }

        /// <summary>지금 할 수 있는 행동 중 하나를 무작위로 고른다(가끔은 턴 종료). 경기는 바꾸지 않는다.</summary>
        public static Step RandomStep(GameController game, Random random)
        {
            Team team = game.State.CurrentTeam;
            var steps = new List<Step>();

            foreach (Unit unit in game.State.GetPlayer(team).AliveUnits.Where(unit => unit.IsOnBoard))
            {
                steps.AddRange(game.GetMoveDestinations(unit.Id).Select(cell => new Step("Move", team, unit.Id, Cell: cell)));
                steps.AddRange(game.GetAttackTargets(unit.Id).Select(target => new Step("Attack", team, unit.Id, TargetId: target.Id)));
                steps.AddRange(game.GetAttackableObstacles(unit.Id).Select(cell => new Step("Obstacle", team, unit.Id, Cell: cell)));

                foreach (SkillInfo skill in game.GetSkills(unit.Id).Where(skill => skill.Usable == SkillFailReason.None && skill.Definition != null))
                {
                    var targets = new List<Position>();
                    while (!game.IsSkillTargetingComplete(unit.Id, skill.Id, targets))
                    {
                        List<Position> next = game.GetSkillTargets(unit.Id, skill.Id, targets);
                        if (next.Count == 0)
                            break;
                        targets.Add(next[random.Next(next.Count)]);
                    }

                    if (game.IsSkillTargetingComplete(unit.Id, skill.Id, targets))
                    {
                        var rotation = skill.CanRotate ? (AreaRotation)random.Next(4) : AreaRotation.R0;
                        steps.Add(new Step("Skill", team, unit.Id, SkillId: skill.Id, Targets: targets, Rotation: rotation));
                    }
                }
            }

            if (game.GetSpell(team)?.Usable == SpellFailReason.None)
            {
                var targets = new List<Position>();
                int targetCount = game.GetSpell(team).Definition.TargetCount;
                while (targets.Count < targetCount)
                {
                    IReadOnlyList<Position> next = game.GetSpellTargets(team, targets);
                    if (next.Count == 0)
                        break;
                    targets.Add(next[random.Next(next.Count)]);
                }

                if (game.GetSpellFailReason(team, targets) == SpellFailReason.None)
                    steps.Add(new Step("Spell", team, Targets: targets));
            }

            // 공격/스킬을 더 자주 골라 상태이상, 장판, 호위, 포격이 쌓이게 한다.
            List<Step> actions = steps.Where(step => step.Kind != "Move").ToList();
            if (steps.Count == 0 || random.NextDouble() < 0.12)
                return new Step("EndTurn", team);
            if (actions.Count > 0 && random.NextDouble() < 0.6)
                return actions[random.Next(actions.Count)];
            return steps[random.Next(steps.Count)];
        }
    }
}
