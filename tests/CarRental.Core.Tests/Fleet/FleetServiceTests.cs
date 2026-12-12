using CarRental.Core.Attachments;
using CarRental.Core.Common;
using CarRental.Core.Fleet;
using CarRental.Core.Tests.Attachments;
using CarRental.Core.Tests.Infrastructure;
using CarRental.Core.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CarRental.Core.Tests.Fleet;

public sealed class FleetFixture : IAsyncLifetime
{
    public const int MaxImages = 3;

    public CoreServicesFixture Core { get; } = new();

    public Task InitializeAsync()
    {
        Core.ConfigureServices = s => s.Configure<UploadOptions>(o => o.MaxImagesPerCar = MaxImages);
        return Core.InitializeAsync();
    }

    public Task DisposeAsync() => Core.DisposeAsync();
}

public class FleetServiceTests : IClassFixture<FleetFixture>
{
    private readonly CoreServicesFixture _core;

    public FleetServiceTests(FleetFixture fixture)
    {
        _core = fixture.Core;
        _core.CurrentUser.UserId = 2;
        _core.CurrentUser.SetRoles(AppRoles.Operations);
        _core.Images.Fail = false;
    }

    [Fact]
    public async Task Category_is_created_updated_and_listed_with_its_deposit()
    {
        var id = (await Service().SaveCategoryAsync(new CategoryEditDto { NameAr = " اقتصادية ", NameEn = "Economy", DepositAmount = 2000 })).Value;

        var edit = (await Service().GetCategoryAsync(id)).Value;
        Assert.Equal("اقتصادية", edit.NameAr);
        edit.DepositAmount = 2500;
        Assert.True((await Service().SaveCategoryAsync(edit)).IsSuccess);

        var listed = (await Service().ListCategoriesAsync()).Value.Single(c => c.Id == id);
        Assert.Equal(2500, listed.DepositAmount);
    }

    [Fact]
    public async Task Category_with_cars_cannot_be_deleted_even_if_retired_but_empty_one_can()
    {
        var used = await NewCategoryAsync();
        var carId = (await Service().SaveCarAsync(Car(used, "DEL 1"))).Value;
        var car = (await Service().GetCarAsync(carId)).Value;
        car.IsActive = false;
        Assert.True((await Service().SaveCarAsync(car)).IsSuccess);

        Assert.Equal(FleetErrors.CategoryInUse, (await Service().DeleteCategoryAsync(used)).Errors.Single().Code);

        var empty = await NewCategoryAsync();
        Assert.True((await Service().DeleteCategoryAsync(empty)).IsSuccess);
        Assert.Equal(CommonErrors.NotFound, (await Service().GetCategoryAsync(empty)).Errors.Single().Code);
    }

    [Fact]
    public async Task Car_slug_is_generated_once_unique_editable_and_validated()
    {
        var category = await NewCategoryAsync();
        var make = "Sl" + Guid.NewGuid().ToString("N")[..8];
        var first = Car(category, "SLUG 1");
        first.Make = $" {make} ";
        first.Model = "Corolla Cross";
        var firstId = (await Service().SaveCarAsync(first)).Value;
        var slug = $"{make.ToLowerInvariant()}-corolla-cross-2024";
        Assert.Equal(slug, (await Service().GetCarAsync(firstId)).Value.Slug);

        // Same make, model and year: a suffix keeps it unique (D48).
        var second = Car(category, "SLUG 2");
        second.Make = make;
        second.Model = "Corolla Cross";
        var secondId = (await Service().SaveCarAsync(second)).Value;
        Assert.Equal($"{slug}-2", (await Service().GetCarAsync(secondId)).Value.Slug);

        // Generated once: renaming the car with an empty slug keeps the link.
        var edit = (await Service().GetCarAsync(firstId)).Value;
        edit.Model = "Camry";
        edit.Slug = null;
        Assert.True((await Service().SaveCarAsync(edit)).IsSuccess);
        Assert.Equal(slug, (await Service().GetCarAsync(firstId)).Value.Slug);

        // Editable, lowercased; invalid and taken slugs are refused on the field.
        edit = (await Service().GetCarAsync(firstId)).Value;
        edit.Slug = $" {make}-Camry ";
        Assert.True((await Service().SaveCarAsync(edit)).IsSuccess);
        Assert.Equal($"{make.ToLowerInvariant()}-camry", (await Service().GetCarAsync(firstId)).Value.Slug);

        var bad = (await Service().GetCarAsync(secondId)).Value;
        bad.Slug = "not a slug!";
        Assert.Equal((FleetErrors.InvalidSlug, nameof(CarEditDto.Slug)), (await Service().SaveCarAsync(bad)).Errors.Select(e => (e.Code, e.Field)).Single());
        bad.Slug = $"{make}-camry";
        Assert.Equal((FleetErrors.DuplicateSlug, nameof(CarEditDto.Slug)), (await Service().SaveCarAsync(bad)).Errors.Select(e => (e.Code, e.Field)).Single());

        // Free again once the car is deleted (filtered unique index, D8).
        Assert.True((await Service().DeleteCarAsync(firstId)).IsSuccess);
        Assert.True((await Service().SaveCarAsync(bad)).IsSuccess);
    }

    [Theory]
    [InlineData("Toyota", "Corolla", 2024, "toyota-corolla-2024")]
    [InlineData("Mercedes-Benz", "C 200", 2023, "mercedes-benz-c-200-2023")]
    [InlineData("تويوتا", "كورولا", 2022, "car-2022")]
    public void Car_slug_comes_from_make_model_and_year(string make, string model, int year, string expected) =>
        Assert.Equal(expected, FleetService.CarSlug(make, model, year));

    [Fact]
    public async Task Featured_toggle_is_saved_and_loaded()
    {
        var category = await NewCategoryAsync();
        var carId = (await Service().SaveCarAsync(Car(category, "FEAT 1"))).Value;
        Assert.False((await Service().GetCarAsync(carId)).Value.IsFeatured);

        var car = (await Service().GetCarAsync(carId)).Value;
        car.IsFeatured = true;
        Assert.True((await Service().SaveCarAsync(car)).IsSuccess);

        Assert.True((await Service().GetCarAsync(carId)).Value.IsFeatured);
    }

    [Fact]
    public async Task Plate_is_unique_after_normalization_and_reusable_after_soft_delete()
    {
        var category = await NewCategoryAsync();
        var first = (await Service().SaveCarAsync(Car(category, " ab 12 cd "))).Value;

        var duplicate = await Service().SaveCarAsync(Car(category, "AB12CD"));
        Assert.Equal(FleetErrors.DuplicatePlate, duplicate.Errors.Single().Code);

        await using (var db = await _core.CreateDbContextAsync())
        {
            var stored = await db.Cars.SingleAsync(c => c.Id == first);
            Assert.Equal("ab 12 cd", stored.PlateNumber);
            Assert.Equal("AB12CD", stored.NormalizedPlate);
        }

        Assert.True((await Service().DeleteCarAsync(first)).IsSuccess);
        Assert.True((await Service().SaveCarAsync(Car(category, "AB 12 CD"))).IsSuccess);
    }

    [Fact]
    public async Task Car_rules_year_category_and_status()
    {
        var category = await NewCategoryAsync();

        var badYear = Car(category, "YEAR 1");
        badYear.Year = _core.Services.GetRequiredService<IClock>().Today.Year + 2;
        Assert.Equal(FleetErrors.YearOutOfRange, (await Service().SaveCarAsync(badYear)).Errors.Single().Code);

        var noCategory = Car(9999, "CAT 1");
        Assert.Equal(FleetErrors.CategoryNotFound, (await Service().SaveCarAsync(noCategory)).Errors.Single().Code);

        var booked = Car(category, "STAT 1");
        booked.Status = CarStatus.Booked;
        Assert.Equal(FleetErrors.StatusNotEditable, (await Service().SaveCarAsync(booked)).Errors.Single().Code);

        var outOfService = Car(category, "STAT 2");
        outOfService.Status = CarStatus.OutOfService;
        Assert.True((await Service().SaveCarAsync(outOfService)).IsSuccess);
    }

    [Fact]
    public async Task System_status_is_kept_when_unchanged_and_cannot_be_set_by_staff()
    {
        var category = await NewCategoryAsync();
        var id = (await Service().SaveCarAsync(Car(category, "SYS 1"))).Value;
        await using (var db = await _core.CreateDbContextAsync())
        {
            (await db.Cars.SingleAsync(c => c.Id == id)).Status = CarStatus.Rented; // as a handover would
            await db.SaveChangesAsync();
        }

        var car = (await Service().GetCarAsync(id)).Value;
        car.Mileage = 12345;
        Assert.True((await Service().SaveCarAsync(car)).IsSuccess);

        car = (await Service().GetCarAsync(id)).Value;
        Assert.Equal(CarStatus.Rented, car.Status);
        car.Status = CarStatus.Maintenance;
        Assert.Equal(FleetErrors.StatusNotEditable, (await Service().SaveCarAsync(car)).Errors.Single().Code);
    }

    [Fact]
    public async Task Stale_car_edit_is_a_concurrency_conflict()
    {
        var category = await NewCategoryAsync();
        var id = (await Service().SaveCarAsync(Car(category, "CONC 1"))).Value;
        var a = (await Service().GetCarAsync(id)).Value;
        var b = (await Service().GetCarAsync(id)).Value;

        a.DailyPrice = 900;
        Assert.True((await Service().SaveCarAsync(a)).IsSuccess);
        b.DailyPrice = 950;

        Assert.Equal(CommonErrors.ConcurrencyConflict, (await Service().SaveCarAsync(b)).Errors.Single().Code);
    }

    [Fact]
    public async Task List_hides_retired_cars_by_default_and_filters_by_plate_and_status()
    {
        var category = await NewCategoryAsync();
        var retired = Car(category, "LIST 9");
        retired.IsActive = false;
        await Service().SaveCarAsync(retired);
        var oos = Car(category, "LIST 8");
        oos.Status = CarStatus.OutOfService;
        await Service().SaveCarAsync(oos);

        var byCategory = (await Service().ListCarsAsync(new CarFilterDto { CategoryId = category })).Value;
        Assert.Equal(["LIST 8"], byCategory.Items.Select(c => c.PlateNumber));

        var withRetired = (await Service().ListCarsAsync(new CarFilterDto { CategoryId = category, IncludeRetired = true })).Value;
        Assert.Equal(2, withRetired.TotalCount);

        var byPlate = (await Service().ListCarsAsync(new CarFilterDto { Search = "list8" })).Value;
        Assert.Single(byPlate.Items);

        var byStatus = (await Service().ListCarsAsync(new CarFilterDto { CategoryId = category, Status = CarStatus.Available })).Value;
        Assert.Empty(byStatus.Items);
    }

    [Fact]
    public async Task Reception_can_view_but_not_manage_and_accountant_cannot_view()
    {
        var category = await NewCategoryAsync();

        _core.CurrentUser.SetRoles(AppRoles.Reception);
        Assert.True((await Service().ListCarsAsync(new CarFilterDto())).IsSuccess);
        Assert.False(Service().CanManage);
        Assert.Equal(CommonErrors.Forbidden, (await Service().SaveCarAsync(Car(category, "PERM 1"))).Errors.Single().Code);
        Assert.Equal(CommonErrors.Forbidden, (await Service().DeleteCategoryAsync(category)).Errors.Single().Code);

        _core.CurrentUser.SetRoles(AppRoles.Accountant);
        Assert.Equal(CommonErrors.Forbidden, (await Service().ListCarsAsync(new CarFilterDto())).Errors.Single().Code);
        Assert.Equal(CommonErrors.Forbidden, (await Service().ListCategoriesAsync()).Errors.Single().Code);
    }

    [Fact]
    public async Task Images_are_reencoded_large_and_thumbnail_first_is_primary_and_limit_applies()
    {
        var carId = (await Service().SaveCarAsync(Car(await NewCategoryAsync(), "IMG 1"))).Value;
        while (_core.Images.RequestedSizes.TryDequeue(out _))
        {
        }

        var first = await Service().AddImageAsync(carId, new MemoryStream(UploadRulesTests.Jpeg));
        var second = await Service().AddImageAsync(carId, new MemoryStream(UploadRulesTests.Png));
        var third = await Service().AddImageAsync(carId, new MemoryStream(UploadRulesTests.Webp));
        var fourth = await Service().AddImageAsync(carId, new MemoryStream(UploadRulesTests.Jpeg));

        Assert.True(first.Value.IsPrimary);
        Assert.False(second.Value.IsPrimary);
        Assert.True(third.IsSuccess);
        Assert.Equal(UploadErrors.TooManyImages, fourth.Errors.Single().Code);
        Assert.Equal([ImageSizes.CarImageMax, ImageSizes.CarThumbnailMax], _core.Images.RequestedSizes.Take(2));
        Assert.True(_core.Storage.Files.ContainsKey((StorageArea.Public, first.Value.Path)));
        Assert.True(_core.Storage.Files.ContainsKey((StorageArea.Public, first.Value.ThumbnailPath)));
        Assert.EndsWith(".webp", first.Value.Path);
    }

    [Fact]
    public async Task The_large_image_size_is_stored_after_scaling()
    {
        var carId = (await Service().SaveCarAsync(Car(await NewCategoryAsync(), "IMG 9"))).Value;
        _core.Images.SourceWidth = 3200;
        _core.Images.SourceHeight = 1800;
        try
        {
            var image = (await Service().AddImageAsync(carId, new MemoryStream(UploadRulesTests.Jpeg))).Value;

            await using var db = await _core.CreateDbContextAsync();
            var stored = await db.CarImages.SingleAsync(i => i.Id == image.Id);
            Assert.Equal(ImageSizes.CarImageMax, stored.Width); // 3200 x 1800 scaled to fit 1600
            Assert.Equal(900, stored.Height);
        }
        finally
        {
            _core.Images.SourceWidth = 1600;
            _core.Images.SourceHeight = 1200;
        }
    }

    [Fact]
    public async Task Pdf_or_undecodable_images_are_rejected()
    {
        var carId = (await Service().SaveCarAsync(Car(await NewCategoryAsync(), "IMG 2"))).Value;

        Assert.Equal(UploadErrors.TypeNotAllowed, (await Service().AddImageAsync(carId, new MemoryStream(UploadRulesTests.Pdf))).Errors.Single().Code);

        _core.Images.Fail = true;
        Assert.Equal(UploadErrors.InvalidImage, (await Service().AddImageAsync(carId, new MemoryStream(UploadRulesTests.Png))).Errors.Single().Code);
    }

    [Fact]
    public async Task Primary_order_and_delete_of_images()
    {
        var carId = (await Service().SaveCarAsync(Car(await NewCategoryAsync(), "IMG 3"))).Value;
        var a = (await Service().AddImageAsync(carId, new MemoryStream(UploadRulesTests.Png))).Value;
        var b = (await Service().AddImageAsync(carId, new MemoryStream(UploadRulesTests.Png))).Value;
        var c = (await Service().AddImageAsync(carId, new MemoryStream(UploadRulesTests.Png))).Value;

        await Service().SetPrimaryImageAsync(b.Id);
        await Service().MoveImageAsync(c.Id, -1);
        var images = (await Service().GetCarAsync(carId)).Value.Images;
        Assert.Equal([a.Id, c.Id, b.Id], images.Select(i => i.Id));
        Assert.Equal(b.Id, images.Single(i => i.IsPrimary).Id);

        await Service().DeleteImageAsync(b.Id);
        images = (await Service().GetCarAsync(carId)).Value.Images;
        Assert.Equal([a.Id, c.Id], images.Select(i => i.Id));
        Assert.Equal(a.Id, images.Single(i => i.IsPrimary).Id); // the next one takes over
    }

    [Fact]
    public async Task Deleting_a_car_soft_deletes_its_images()
    {
        var carId = (await Service().SaveCarAsync(Car(await NewCategoryAsync(), "IMG 4"))).Value;
        var image = (await Service().AddImageAsync(carId, new MemoryStream(UploadRulesTests.Png))).Value;

        Assert.True((await Service().DeleteCarAsync(carId)).IsSuccess);

        await using var db = await _core.CreateDbContextAsync();
        Assert.True((await db.CarImages.IgnoreQueryFilters().SingleAsync(i => i.Id == image.Id)).IsDeleted);
        Assert.True((await db.Cars.IgnoreQueryFilters().SingleAsync(c => c.Id == carId)).IsDeleted);
    }

    private FleetService Service() => _core.CreateScope().ServiceProvider.GetRequiredService<FleetService>();

    private async Task<int> NewCategoryAsync() =>
        (await Service().SaveCategoryAsync(new CategoryEditDto { NameAr = "فئة", NameEn = $"Cat {Guid.NewGuid():N}"[..20], DepositAmount = 1000 })).Value;

    private static CarEditDto Car(int categoryId, string plate) => new()
    {
        PlateNumber = plate,
        Make = "Toyota",
        Model = "Corolla",
        Year = 2024,
        Color = CarColor.White,
        CategoryId = categoryId,
        DailyPrice = 1200,
        Mileage = 1000,
        Status = CarStatus.Available,
        IsActive = true,
    };
}
