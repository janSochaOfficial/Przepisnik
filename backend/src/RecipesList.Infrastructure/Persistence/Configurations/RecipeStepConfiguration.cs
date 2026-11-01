using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RecipesList.Core.Recipes;

namespace RecipesList.Infrastructure.Persistence.Configurations;

internal sealed class RecipeStepConfiguration : IEntityTypeConfiguration<RecipeStep>
{
    public void Configure(EntityTypeBuilder<RecipeStep> b)
    {
        b.HasKey(x => x.Id);
        b.HasIndex(x => new { x.RecipeId, x.Section, x.Position });
        b.Property(x => x.Blocks).HasJsonbConversion();

        // Photo access checks look for an image id inside these documents (D-52).
        b.HasIndex(x => x.Blocks).HasMethod("gin").HasOperators("jsonb_path_ops");
    }
}
