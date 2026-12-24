using System.Reflection.Emit;
using Assets.Scripts;
using Assets.Scripts.Atmospherics;
using Assets.Scripts.GridSystem;
using HarmonyLib;
using Mono.Cecil;

namespace MillersTide;

internal static class TideRoomWater
{
    // Production supply tracking and world guards run in BasinChecks.
    internal static TideStillWaterBudget WinterFor(GridController world) => throw new NotSupportedException();
}

internal static class IceChecks
{
    private static GasMixture Water(double amount, double temperature)
    {
        var gas = GasMixtureHelper.Create();
        gas.Water.AddAtTemperature(new TemperatureKelvin(temperature), new MoleQuantity(amount));
        gas.PollutedWater.AddAtTemperature(new TemperatureKelvin(temperature), new MoleQuantity(amount));
        return gas;
    }

    private static GasMixture Freeze(GasMixture source, TideStillWaterBudget budget, bool moving = false)
    {
        var frozen = source.CheckForIceFormation(new PressurekPa(100), new MoleQuantity(50));
        TideStillWater.SelectWater(ref frozen, in source, budget, moving);
        return frozen;
    }

    internal static void Run(Action<bool, string> check)
    {
        var assembly = typeof(Atmosphere).Module;
        using var game = ModuleDefinition.ReadModule(assembly.FullyQualifiedName);
        var opcodes = typeof(OpCodes).GetFields().Select(f => (OpCode)f.GetValue(null)).ToDictionary(op => op.Value);
        var code = game.GetType(typeof(Atmosphere).FullName).Methods.Single(m => m.Name == nameof(Atmosphere.StateChange))
            .Body.Instructions.Select(i => new CodeInstruction(opcodes[i.OpCode.Value], i.Operand switch
            {
                MethodReference m => assembly.ResolveMethod(m.MetadataToken.ToInt32()),
                _ => i.Operand
            })).ToList();
        int count = code.Count;
        check(TideStillWater.PatchIceChecks(code) && code.Count == count + 2 &&
            code.Count(c => c.operand is System.Reflection.MethodInfo m && m.DeclaringType == typeof(TideStillWater)) == 2 &&
            code.Count(c => c.Calls(typeof(GasMixture).GetMethod(nameof(GasMixture.CheckForIceFormation)))) == 1 &&
            code.Count(c => c.Calls(typeof(AtmosphereHelper).GetMethod(nameof(AtmosphereHelper.FreezeWorldAtmosphere)))) == 1 &&
            !TideStillWater.PatchIceChecks(code), "Installed game ice hooks preserve room inventory and native spawning");

        var budget = new TideStillWaterBudget();
        void Mix() => budget.BeginMix(null, null, new());
        Mix();
        check(!budget.TryReserve(), "A loaded save waits for its first ice survey");
        budget.Survey(0);
        var small = Water(20, 270);
        check(small.CheckForIceFormation(new PressurekPa(100), new MoleQuantity(50)).GetTotalMolesLiquids.ToDouble() == 0 &&
            Freeze(Water(2, 270), budget).GetTotalMolesLiquids.ToDouble() == 0 &&
            Freeze(Water(250, 280), budget).GetTotalMolesLiquids.ToDouble() == 0 &&
            Freeze(Water(250, 270), budget, true).GetTotalMolesLiquids.ToDouble() == 0 &&
            Freeze(small, budget).GetTotalMolesLiquids.ToDouble() == 40 &&
            Freeze(small, budget).GetTotalMolesLiquids.ToDouble() == 0,
            "Visible cold puddles freeze, trace moisture and moving or warm liquid do not consume stack slots");
        Mix();
        var puddle = Water(20, 275);
        puddle.Water.Clear();
        check(TidePuddleEvaporation.IsShallow(puddle.VolumeLiquids.ToDouble() * puddle.InWorldLiquidVolumeMultiplier(), 8000) &&
            Freeze(puddle, budget).PollutedWater.Quantity.ToDouble() == 20,
            "A shallow 17.6 world litre polluted puddle forms a native partial ice stack at 1.85 C");
        Mix();
        var cool = Water(100, 275);
        cool.LiquidNitrogen.AddAtTemperature(new TemperatureKelvin(30), new MoleQuantity(100));
        var ice = Freeze(cool, budget);
        check(ice.Water.Quantity.ToDouble() == 0 && ice.PollutedWater.Quantity.ToDouble() == 100 &&
            ice.LiquidNitrogen.Quantity.ToDouble() == 100 && Freeze(cool, budget, true).LiquidNitrogen.Quantity.ToDouble() == 100,
            "Native clean and polluted freezing points and unrelated frozen substances survive the water guard");
        foreach (double amount in new[] { 2500, 2500.1, 2549.9, 5001, 9012.34 })
        {
            var water = Water(amount, 260);
            double energy = water.TotalEnergy.ToDouble();
            double total = 0;
            for (int i = 0; i < 6 && water.GetTotalMolesLiquids.ToDouble() > 0; i++)
            {
                Mix();
                var proposal = Freeze(water, budget);
                var removed = water.RemoveAndReturn(proposal, AtmosphereHelper.MatterState.All);
                var stack = GasMixtureHelper.RemoveStackWorthOfFrozenGas(ref proposal);
                if (proposal.GetTotalMolesLiquids.ToDouble() != 0 || !stack.Equals(removed))
                    throw new InvalidOperationException("Unexpected native ice overflow or loss");
                total += removed.GetTotalMolesLiquids.ToDouble();
                energy -= removed.TotalEnergy.ToDouble();
            }
            check(Math.Abs(total - 2 * amount) < 1e-7 && Math.Abs(energy) < 1e-5,
                $"Exactly {amount} mol per species preserved through bounded native ice conversion");
        }
        Mix();
        budget.Survey(TideStillWaterBudget.LooseStackLimit);
        check(!budget.TryReserve(), "Existing loose stacks hold additional frozen water in its cell");
        budget.Survey(0);
        int granted = 0;
        Parallel.For(0, 1024, _ => { if (budget.TryReserve()) Interlocked.Increment(ref granted); });
        check(granted == TideStillWaterBudget.StacksPerMix, "Concurrent atmosphere jobs share one ice budget");
        budget = new TideStillWaterBudget();
        budget.Survey(29);
        Mix();
        granted = 0;
        Parallel.For(0, 1024, _ => { if (budget.TryReserve()) Interlocked.Increment(ref granted); });
        check(granted == 1, "29 loose stacks allow one more across all workers");
        budget.Survey(29);
        Mix();
        check(!budget.TryReserve(), "A survey before delayed spawn cannot grant the 30th slot twice");
        var steam = Water(100, 260);
        steam.Steam.AddAtTemperature(new TemperatureKelvin(260), new MoleQuantity(6000));
        budget.Survey(30);
        Mix();
        check(Freeze(steam, budget).GetTotalMolesGassesAndLiquids.ToDouble() == 0 &&
            steam.GetTotalMolesGassesAndLiquids.ToDouble() == 6200, "At cap all three water species stay in place");
        steam.Water.Clear();
        steam.PollutedWater.Clear();
        budget.Survey(29);
        Mix();
        var thawedSlot = Freeze(steam, budget);
        check(thawedSlot.Steam.Quantity.ToDouble() == 2500 && thawedSlot.GetTotalMolesLiquids.ToDouble() == 0,
            "Collection frees a single slot and even vented steam forms at most one stack");

        var floor = new WorldGrid(-10, 190, 30);
        var sites = new List<KeyValuePair<WorldGrid, float>>();
        GasMixture Crust(GasMixture water, float depth = .1f, bool moving = false)
        {
            var result = water.CheckForIceFormation(new PressurekPa(100), new MoleQuantity(50));
            TideStillWater.SelectWater(ref result, in water, budget, moving, floor, depth);
            return result;
        }
        foreach (double quantity in new[] { 20d, 50d, 250d, 250.1d, 390d })
        {
            budget = new TideStillWaterBudget();
            budget.Survey(29);
            var water = Water(quantity, 275);
            water.Water.Clear();
            Mix();
            check(Crust(water).GetTotalMolesLiquids.ToDouble() == 0, "Settled winter puddle waits for a miner");
            Mix();
            check(budget.Snapshot(sites) && sites.Count == 1 && sites[0].Key == floor &&
                !budget.Request(floor, .25f), "The active surface must match the mining request");
            Crust(water);
            int wins = 0;
            Parallel.For(0, 100, _ => { if (budget.Request(floor, .1f)) Interlocked.Increment(ref wins); });
            Mix();
            check(wins == 1 && !budget.TryReserve(), "Only one miner can claim the last ice stack, ahead of automatic ice");
            var result = Crust(water);
            double amount = result.PollutedWater.Quantity.ToDouble();
            var debit = water.RemoveAndReturn(result, AtmosphereHelper.MatterState.All);
            var payout = GasMixtureHelper.RemoveStackWorthOfFrozenGas(ref result);
            check(amount > 0 && amount <= 250 && debit.Equals(payout) &&
                amount == payout.GetTotalMolesGassesAndLiquids.ToDouble() &&
                Math.Abs(water.PollutedWater.Quantity.ToDouble() + amount - quantity) < 1e-6 &&
                (quantity <= 250 ? quantity == amount : quantity - amount >= 49.99999) &&
                !budget.Request(floor, .1f), $"Exact native polluted-water yield and one debit for {quantity} mol");
        }
        foreach (string reason in new[] { "thaw", "drain", "flow", "filled", "limit" })
        {
            budget = new TideStillWaterBudget();
            budget.Survey(0);
            Mix();
            Crust(puddle);
            Mix();
            Crust(puddle);
            check(budget.Request(floor, .1f), "A new frost patch is mineable");
            Mix();
            if (reason == "limit") budget.Survey(30);
            var sample = reason == "thaw" ? Water(100, 300) : reason == "drain" ? Water(0, 260) : puddle;
            check(Crust(sample, reason == "filled" ? .26f : .1f, reason == "flow").GetTotalMolesLiquids.ToDouble() == 0,
                "Pending harvest rejected on " + reason);
            Mix();
            budget.Survey(0);
            check(Crust(puddle).GetTotalMolesLiquids.ToDouble() == 0, "No stale harvest on return");
        }
        Mix();
        check(Crust(puddle, .6f).PollutedWater.Quantity.ToDouble() == 20, "A deep pool retains automatic freezing");
    }
}
