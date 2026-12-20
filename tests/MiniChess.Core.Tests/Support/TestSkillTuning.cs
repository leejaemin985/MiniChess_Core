using MiniChess.Core.Characters;

namespace MiniChess.Core.Tests.Support
{
    /// <summary>
    /// 스킬 동작 테스트용 고정 수치. 밸런스 프리셋(PrototypeTestPreset)과 따로 두어, 프리셋 수치를 바꿔도 규칙 테스트가 깨지지 않게 한다.
    /// TestGame.CreateRules(최대 AP 6)에서 모든 스킬을 쓸 수 있는 크기다. 테스트가 기대하는 값이 여기에 있으니 바꾸면 테스트도 함께 고친다.
    /// </summary>
    public static class TestSkillTuning
    {
        public static SkillTuning Create()
        {
            var t = new SkillTuning();

            t.Root.BlocksExternalMoves = false;

            t.Warrior.Smash.ApCost = 3;
            t.Warrior.Smash.Range = 1;
            t.Warrior.Smash.Damage = 5;

            t.Warrior.Dash.ApCost = 3;
            t.Warrior.Dash.Range = 3;
            t.Warrior.Dash.Damage = 3;

            t.Archer.AimedShot.ApCost = 3;
            t.Archer.AimedShot.Range = 5;
            t.Archer.AimedShot.Damage = 3;

            t.Flame.FlameZone.ApCost = 5;
            t.Flame.FlameZone.Range = 3;
            t.Flame.FlameZone.Area.Shape = new[]
            {
                ".#.",
                "#@#",
                ".#.",
            };
            t.Flame.FlameZone.ImpactDamage = 2;
            t.Flame.FlameZone.Damage = 3;
            t.Flame.FlameZone.Lifetime = 2;
            t.Flame.FlameZone.MaxActive = 1;

            t.Flame.CompressedShell.ApCost = 3;
            t.Flame.CompressedShell.Range = 3;
            t.Flame.CompressedShell.ImpactDamage = 3;
            t.Flame.CompressedShell.BurnDamage = 1;
            t.Flame.CompressedShell.BurnTriggers = 2;

            t.Chemist.RootTrap.ApCost = 3;
            t.Chemist.RootTrap.Range = 3;
            t.Chemist.RootTrap.Damage = 4;
            t.Chemist.RootTrap.RootTurns = 1;
            t.Chemist.RootTrap.MaxActive = 2;
            t.Chemist.RootTrap.Lifetime = 3;
            t.Chemist.RootTrap.SingleUse = true;

            t.Chemist.PoisonGas.ApCost = 3;
            t.Chemist.PoisonGas.Range = 3;
            t.Chemist.PoisonGas.Area.Shape = new[]
            {
                "##",
                "@#",
            };
            t.Chemist.PoisonGas.PoisonDamage = 1;
            t.Chemist.PoisonGas.PoisonTurns = 2;
            t.Chemist.PoisonGas.Lifetime = 2;
            t.Chemist.PoisonGas.MaxActive = 1;

            t.ChainGuard.Guard.ApCost = 3;
            t.ChainGuard.Guard.Range = 2;
            t.ChainGuard.Guard.MaxDistance = 2;
            t.ChainGuard.Guard.DamageReduction = 1;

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
            t.Gardener.HealingMeadow.Heal = 2;
            t.Gardener.HealingMeadow.Lifetime = 2;
            t.Gardener.HealingMeadow.MaxActive = 1;

            t.Gardener.SingleShield.ApCost = 3;
            t.Gardener.SingleShield.Range = 2;
            t.Gardener.SingleShield.Amount = 3;

            t.Mortar.Bombard.ApCost = 4;
            t.Mortar.Bombard.InstalledApCost = 3;
            t.Mortar.Bombard.Range = 4;
            t.Mortar.Bombard.Area.Shape = new[]
            {
                ".#.",
                "#@#",
                ".#.",
            };
            t.Mortar.Bombard.Damage = 5;
            t.Mortar.Bombard.MaxActive = 1;
            t.Mortar.Bombard.InstallShieldAmount = 2;

            t.Mortar.Uninstall.ApCost = 2;

            t.Mortar.ShockShell.ApCost = 3;
            t.Mortar.ShockShell.Range = 3;
            t.Mortar.ShockShell.Damage = 1;
            t.Mortar.ShockShell.PushCells = 2;
            t.Mortar.ShockShell.LimitCells = 2;
            t.Mortar.ShockShell.LimitTurns = 1;

            t.Scythe.Slash.ApCost = 3;
            t.Scythe.Slash.Range = 2;
            t.Scythe.Slash.Area.Shape = new[] { "#@##" };
            t.Scythe.Slash.Damage = 3;

            t.Scythe.ShadowClone.ApCost = 3;
            t.Scythe.ShadowClone.Range = 1;
            t.Scythe.ShadowClone.CloneHp = 4;
            t.Scythe.ShadowClone.CloneAttackRange = 1;
            t.Scythe.ShadowClone.MarkBonusDamage = 2;
            t.Scythe.CloneSwap.ApCost = 1;
            t.Scythe.CloneBlink.ApCost = 1;
            t.Scythe.CloneBlink.Range = 4;

            t.Seamstress.Warp.ApCost = 2;
            t.Seamstress.Warp.Range = 3;

            t.Seamstress.Obstacle.ApCost = 3;
            t.Seamstress.Obstacle.Range = 3;
            t.Seamstress.Obstacle.Area.Shape = new[] { "@#" };
            t.Seamstress.Obstacle.Hp = 4;
            t.Seamstress.Obstacle.Lifetime = 2;
            t.Seamstress.Obstacle.MaxActive = 1;

            t.Assassin.Shuriken.ApCost = 2;
            t.Assassin.Shuriken.Range = 3;
            t.Assassin.Shuriken.Damage = 2;
            t.Assassin.Shuriken.RetreatCells = 1;
            t.Assassin.ChainSlash.ApCost = 4;
            t.Assassin.ChainSlash.Range = 3;
            t.Assassin.ChainSlash.ChainRange = 2;
            t.Assassin.ChainSlash.MaxTargets = 2;
            t.Assassin.ChainSlash.SingleDamage = 5;
            t.Assassin.ChainSlash.MultiDamage = 3;

            t.Sculptor.Seal.ApCost = 4;
            t.Sculptor.Seal.Range = 3;
            t.Sculptor.Correction.ApCost = 2;
            t.Sculptor.Correction.Range = 3;
            t.Sculptor.Correction.Damage = 2;
            t.Sculptor.Correction.PushCells = 2;

            t.Inquisitor.Purify.ApCost = 3;
            t.Inquisitor.Purify.Range = 2;
            t.Inquisitor.Judgment.ApCost = 3;
            t.Inquisitor.Judgment.Range = 1;
            t.Inquisitor.Judgment.Damage = 3;
            t.Inquisitor.Judgment.PushCells = 2;

            t.Archer.Bola.ApCost = 3;
            t.Archer.Bola.Range = 3;
            t.Archer.Bola.Damage = 1;
            t.Archer.Bola.MaxCells = 1;
            t.Archer.Bola.TargetTurns = 1;

            return t;
        }
    }
}
