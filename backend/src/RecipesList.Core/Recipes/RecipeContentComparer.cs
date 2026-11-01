namespace RecipesList.Core.Recipes;

/// <summary>
/// Decides whether a recipe write really changes the content of a stored recipe: title, description, cover, times,
/// servings, tags, utensils, ingredients (product, quantity, note, optional, order) or steps (PROJECT §4.8). Only such
/// a change lifts the import lock, so a no-op save doesn't. Row ids don't count, only what the rows say.
/// Compares with the same normalization <see cref="RecipeService"/> applies when it saves.
/// </summary>
public static class RecipeContentComparer
{
    /// <summary>
    /// True when saving <paramref name="input"/> would change <paramref name="recipe"/>, whose ingredients, steps, tags
    /// and utensils must be loaded. System tags are computed, so they are left out on both sides.
    /// </summary>
    public static bool Differs(Recipe recipe, RecipeWriteInput input, IReadOnlySet<Guid> systemTagIds)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(systemTagIds);

        return recipe.Title != input.Title.Trim()
            || recipe.Description != BlankToNull(input.Description)
            || recipe.CoverImageId != input.CoverImageId
            || recipe.PrepMinutes != input.PrepMinutes
            || recipe.CookMinutes != input.CookMinutes
            || recipe.Servings != input.Servings
            || !SameTags(recipe, input, systemTagIds)
            || !recipe.Utensils.Select(u => u.UtensilId).ToHashSet().SetEquals(input.UtensilIds)
            || !SameIngredients(recipe, input)
            || !SameSteps(recipe, StepSection.Prep, input.PrepSteps)
            || !SameSteps(recipe, StepSection.Instructions, input.InstructionSteps);
    }

    private static string? BlankToNull(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    private static bool SameTags(Recipe recipe, RecipeWriteInput input, IReadOnlySet<Guid> systemTagIds)
    {
        var stored = recipe.Tags.Select(t => t.TagId).Where(id => !systemTagIds.Contains(id)).ToHashSet();
        return stored.SetEquals(input.TagIds.Where(id => !systemTagIds.Contains(id)));
    }

    private static bool SameIngredients(Recipe recipe, RecipeWriteInput input)
    {
        var stored = recipe.Ingredients.OrderBy(i => i.Position).ToList();
        if (stored.Count != input.Ingredients.Count)
        {
            return false;
        }

        for (var i = 0; i < stored.Count; i++)
        {
            var (row, sent) = (stored[i], input.Ingredients[i]);
            if (row.ProductId != sent.ProductId
                || row.Quantity != sent.Quantity
                || row.Note != BlankToNull(sent.Note)
                || row.Optional != sent.Optional)
            {
                return false;
            }
        }

        return true;
    }

    private static bool SameSteps(Recipe recipe, StepSection section, IReadOnlyList<StepWriteInput> sent)
    {
        var stored = recipe.Steps.Where(s => s.Section == section).OrderBy(s => s.Position).ToList();
        if (stored.Count != sent.Count)
        {
            return false;
        }

        for (var i = 0; i < stored.Count; i++)
        {
            if (!stored[i].Blocks.SequenceEqual(sent[i].Blocks))
            {
                return false;
            }
        }

        return true;
    }
}
