using System;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace Gearwright.Steam;

// Liquid quantities use the base game's 100 portions per litre.
internal sealed record VatRecipe(string Surface, int Ingredients, int Turns, bool Heated,
    int RestHours, string Product, int Yield, bool Liquid = false)
{
    internal static VatRecipe? For(string code)
    {
        if (code == "game:rot") return new("mash", 16, 12, true, 48, "gearwright:fertilizer-mash", 4);
        if (code.StartsWith("game:pressedmash-", StringComparison.Ordinal))
            return new("mash", 8, 12, true, 48, "gearwright:fertilizer-mash", 2);
        if (code == "game:flaxfibers") return new("pulp", 16, 24, true, 0, "game:pulp-linen", 4);
        if (code == "game:grain-sunflower") return Biofuel("grain", 12);
        if (code == "game:grain-flax") return Biofuel("grain", 8);
        if (code == "game:vegetable-parsnip") return Biofuel("pulp", 12);
        if (code is "game:grain-spelt" or "game:grain-rye" or "game:grain-rice" or "game:grain-amaranth")
            return new("grain", 10, 20, true, 168, "game:ciderportion-" + code["game:grain-".Length..], 200, true);
        if (!code.StartsWith("game:fruit-", StringComparison.Ordinal)) return null;
        string fruit = code["game:fruit-".Length..];
        if (fruit is "redapple" or "yellowapple" or "pinkapple") fruit = "apple";
        return new("fruit", 8, 10, false, 168, "game:ciderportion-" + fruit, 200, true);
    }

    private static VatRecipe Biofuel(string surface, int ingredients) =>
        new(surface, ingredients, 16, true, 0, LiquidFuelBurner.Biofuel, 200, true);
}

internal sealed class VatBatch
{
    internal const string Key = "gearwrightProcessVat";
    private const int CurrentSchema = 2;
    private ITreeAttribute template = new TreeAttribute();
    public string Ingredient { get; private set; } = "";
    public ITreeAttribute Attributes { get; private set; } = new TreeAttribute();
    public VatRecipe? Recipe { get; private set; }
    public int Count { get; private set; }
    public int Water { get; private set; }
    public double Turns { get; private set; }
    public double RestUntil { get; private set; } = -1;
    public int Remaining { get; private set; }
    public bool Full => Recipe != null && Count == Recipe.Ingredients;
    public bool Locked => RestUntil >= 0 || Remaining > 0;
    public bool Empty => Count == 0 && Water == 0 && Remaining == 0;
    public double FillFraction => Recipe == null ? 0 : Remaining > 0 ? (double)Remaining / Recipe.Yield :
        (double)Count / Recipe.Ingredients;

    public void Store(ItemStack supplied, VatRecipe recipe)
    {
        Ingredient = supplied.Collectible.Code.ToString();
        Attributes = supplied.Attributes.Clone();
        Recipe = recipe;
        Count = supplied.StackSize;
    }
    public void DrainWater(int portions) => Water -= portions;
    public void RemoveIngredients(int amount)
    {
        Count -= amount;
        Turns = 0;
        if (Count == 0) ClearIngredient();
    }
    public void Stir(double turns, double now)
    {
        if (!Full || Locked || !double.IsFinite(turns) || turns <= 0 || !double.IsFinite(now) || now < 0) return;
        Turns = Math.Min(Recipe!.Turns, Turns + turns);
        if (Turns < Recipe.Turns) return;
        RestUntil = now + Recipe.RestHours;
        FinishRest(now);
    }
    public void FinishRest(double now)
    {
        if (RestUntil < 0 || !double.IsFinite(now) || now < RestUntil) return;
        Remaining = Recipe!.Yield;
        RestUntil = -1;
        Count = 0;
        Turns = 0;
        Attributes = new TreeAttribute();
    }
    public void TakeProduct(int amount)
    {
        Remaining -= amount;
        if (Remaining == 0) ClearIngredient();
    }
    private void ClearIngredient()
    {
        Ingredient = "";
        Recipe = null;
        Attributes = new TreeAttribute();
    }
    public ITreeAttribute Write()
    {
        var doc = template.Clone();
        doc.SetInt("schemaVersion", CurrentSchema);
        doc.SetString("ingredient", Ingredient);
        doc["ingredientAttributes"] = Attributes.Clone();
        doc.SetInt("count", Count);
        doc.SetInt("water", Water);
        doc.SetDouble("turns", Turns);
        doc.SetDouble("restUntil", RestUntil);
        doc.SetInt("remaining", Remaining);
        return doc;
    }
    public static VatBatch? Read(IAttribute? source, IWorldAccessor world)
    {
        if (source == null) return new();
        if (source is not ITreeAttribute doc || doc["schemaVersion"] is not IntAttribute { value: 1 or CurrentSchema } schema ||
            doc["ingredient"] is not StringAttribute name || name.value == null ||
            doc["ingredientAttributes"] is not ITreeAttribute attributes || doc["count"] is not IntAttribute count ||
            doc["water"] is not IntAttribute { value: >= 0 and <= 1000 } water ||
            doc["turns"] is not DoubleAttribute turns || !double.IsFinite(turns.value) || turns.value < 0 ||
            doc["restUntil"] is not DoubleAttribute rest || !double.IsFinite(rest.value) || (rest.value < 0 && rest.value != -1) ||
            doc["remaining"] is not IntAttribute { value: >= 0 } output) return null;
        var recipe = VatRecipe.For(name.value);
        var batch = new VatBatch { template = doc.Clone(), Ingredient = name.value, Attributes = attributes.Clone(),
            Recipe = recipe, Count = count.value, Water = water.value, Turns = turns.value, RestUntil = rest.value, Remaining = output.value };
        if (schema.value == 1 && !batch.MigrateFromOne()) return null;
        if (name.value == "") return batch.Count == 0 && batch.Turns == 0 && !batch.Locked ? batch : null;
        if (recipe == null || world.GetItem(new AssetLocation(name.value)) == null || world.GetItem(new AssetLocation(recipe.Product)) == null ||
            batch.Count < 0 || batch.Count > recipe.Ingredients || batch.Turns > recipe.Turns) return null;
        if (batch.Remaining > 0) return batch.Remaining <= recipe.Yield && batch.Count == 0 &&
            batch.Turns == 0 && batch.RestUntil == -1 ? batch : null;
        if (batch.Count == 0 || (batch.Turns > 0 && !batch.Full) ||
            (batch.RestUntil >= 0) != (batch.Turns == recipe.Turns) || (batch.RestUntil >= 0 && recipe.RestHours == 0)) return null;
        return batch;
    }

    // Schema one required the exact water charge before the first turn.
    // Validate that contract before keeping any water as a recoverable
    // balance. The new recipe never spends it, even on an already resting batch.
    private bool MigrateFromOne()
    {
        if (Recipe != null)
        {
            int charge = Recipe.Product switch {
                LiquidFuelBurner.Biofuel or "gearwright:fertilizer-mash" => 400,
                "game:pulp-linen" => 800,
                _ => Recipe.Heated ? 1000 : 0
            };
            if (Water > charge || (Turns > 0 && Water != charge) || (Remaining > 0 && Water != 0)) return false;
        }
        template.SetInt("schemaVersion", 2);
        return true;
    }
}
