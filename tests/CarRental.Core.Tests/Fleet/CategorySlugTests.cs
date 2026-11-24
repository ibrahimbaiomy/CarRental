using CarRental.Core.Common;
using CarRental.Core.Fleet;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Fleet;

public class SlugsTests
{
    [Theory]
    [InlineData("Economy", "economy")]
    [InlineData("  SUV 4x4  ", "suv-4x4")]
    [InlineData("Luxury & Sport!!", "luxury-sport")]
    [InlineData("--Mini--Van--", "mini-van")]
    [InlineData("اقتصادية", "category")]
    [InlineData("", "category")]
    public void FromName_builds_lowercase_hyphenated_slugs(string name, string expected)
    {
        Assert.Equal(expected, Slugs.FromName(name, "category"));
    }

    [Theory]
    [InlineData("economy", true)]
    [InlineData("suv-4x4", true)]
    [InlineData("Economy", false)]
    [InlineData("-economy", false)]
    [InlineData("eco--nomy", false)]
    [InlineData("eco nomy", false)]
    [InlineData("", false)]
    public void IsValid_accepts_only_lowercase_hyphenated_words(string slug, bool valid)
    {
        Assert.Equal(valid, Slugs.IsValid(slug));
    }
}

public class CategorySlugTests : IClassFixture<CoreServicesFixture>
{
    private readonly CoreServicesFixture _core;

    public CategorySlugTests(CoreServicesFixture core)
    {
        _core = core;
        _core.CurrentUser.UserId = 2;
        _core.CurrentUser.SetRoles(AppRoles.Operations);
    }

    [Fact]
    public async Task Slug_is_generated_from_the_english_name_and_made_unique()
    {
        var first = await SaveAsync(new CategoryEditDto { NameAr = "عائلية", NameEn = "Family Van" });
        var second = await SaveAsync(new CategoryEditDto { NameAr = "عائلية 2", NameEn = "Family  VAN" });

        Assert.Equal("family-van", (await Service().GetCategoryAsync(first)).Value.Slug);
        Assert.Equal("family-van-2", (await Service().GetCategoryAsync(second)).Value.Slug);
    }

    [Fact]
    public async Task Slug_stays_the_same_when_the_name_changes_unless_edited()
    {
        var id = await SaveAsync(new CategoryEditDto { NameAr = "رياضية", NameEn = "Sport" });

        var edit = (await Service().GetCategoryAsync(id)).Value;
        edit.NameEn = "Sport Plus";
        edit.Slug = null;
        Assert.True((await Service().SaveCategoryAsync(edit)).IsSuccess);
        Assert.Equal("sport", (await Service().GetCategoryAsync(id)).Value.Slug);

        edit = (await Service().GetCategoryAsync(id)).Value;
        edit.Slug = " Sport-Plus ";
        Assert.True((await Service().SaveCategoryAsync(edit)).IsSuccess);
        Assert.Equal("sport-plus", (await Service().GetCategoryAsync(id)).Value.Slug);
    }

    [Fact]
    public async Task Invalid_or_duplicate_slug_is_rejected_and_a_deleted_slug_can_be_reused()
    {
        var taken = await SaveAsync(new CategoryEditDto { NameAr = "فاخرة", NameEn = "Luxury", Slug = "luxury" });

        var invalid = await Service().SaveCategoryAsync(new CategoryEditDto { NameAr = "س", NameEn = "X", Slug = "bad slug!" });
        Assert.Equal(FleetErrors.InvalidSlug, invalid.Errors.Single().Code);

        var duplicate = await Service().SaveCategoryAsync(new CategoryEditDto { NameAr = "س", NameEn = "Y", Slug = "luxury" });
        Assert.Equal(FleetErrors.DuplicateSlug, duplicate.Errors.Single().Code);

        Assert.True((await Service().DeleteCategoryAsync(taken)).IsSuccess);
        Assert.True((await Service().SaveCategoryAsync(new CategoryEditDto { NameAr = "س", NameEn = "Z", Slug = "luxury" })).IsSuccess);
    }

    private FleetService Service() => _core.CreateScope().ServiceProvider.GetRequiredService<FleetService>();

    private async Task<int> SaveAsync(CategoryEditDto dto)
    {
        var result = await Service().SaveCategoryAsync(dto);
        Assert.True(result.IsSuccess, string.Join(",", result.Errors.Select(e => e.Code)));
        return result.Value;
    }
}
