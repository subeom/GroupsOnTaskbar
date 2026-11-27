using GroupsOnTaskbar.Core.Models;
using GroupsOnTaskbar.Core.Placement;
using GroupsOnTaskbar.Core.Presentation;

namespace GroupsOnTaskbar.Tests;

public sealed class FanPresentationBuilderTests
{
    [Fact]
    public void Create_WhenRequestedGroupExists_BuildsOnlyThatGroup()
    {
        var requestedId = Guid.Parse("3D465112-E9E4-46E3-BD13-5B0A9DDB8D3A");
        var requestedShortcut = TestConfiguration.WindowsShortcut(
            Guid.Parse("F93F88F5-2467-4F86-88D7-2B6F424E9034"),
            "Requested app",
            @"C:\Apps\Requested.exe");
        var configuration = TestConfiguration.V2(
            TestConfiguration.Group(
                Guid.Parse("4499A613-D530-499D-B5D6-76AF46B1297D"),
                "Other",
                TestConfiguration.WindowsShortcut(Guid.NewGuid(), "Other app")),
            TestConfiguration.Group(requestedId, "Requested", requestedShortcut));
        var layout = FanLayoutCalculator.Calculate(
            1,
            TaskbarEdge.Bottom,
            LabelDisplayMode.HoverOrFocus);

        var presentation = FanPresentationBuilder.Create(
            configuration,
            requestedId,
            layout,
            path => true);

        Assert.Equal(requestedId, presentation.GroupId);
        Assert.Equal("Requested", presentation.GroupName);
        Assert.Equal(LabelDisplayMode.HoverOrFocus, presentation.LabelDisplayMode);
        Assert.Equal(layout.NoticeCardRequired, presentation.NoticeCardRequired);
        Assert.Collection(
            presentation.Items,
            item =>
            {
                Assert.Equal(requestedShortcut.Id, item.Id);
                Assert.Equal("Requested app", item.DisplayName);
                Assert.Equal(@"C:\Apps\Requested.exe", item.TargetPath);
                Assert.Equal(TargetAvailability.Available, item.Availability);
                Assert.True(item.IsAvailable);
                Assert.Equal(layout.Items[0], item.Placement);
            });
        Assert.Collection(
            presentation.ItemPlacements,
            placement => Assert.Equal(layout.Items[0], placement));
    }

    [Fact]
    public void Create_WhenTargetPathDoesNotExist_KeepsMissingTargetVisible()
    {
        var shortcut = TestConfiguration.WindowsShortcut(
            Guid.NewGuid(),
            "Moved app",
            @"C:\Old\Moved.exe");
        var group = TestConfiguration.Group(Guid.NewGuid(), "Work", shortcut);

        var presentation = FanPresentationBuilder.Create(
            TestConfiguration.V2(group),
            group.Id,
            FanLayoutCalculator.Calculate(1, TaskbarEdge.Bottom, LabelDisplayMode.HoverOrFocus),
            path => false);

        var item = Assert.Single(presentation.Items);
        Assert.False(item.IsAvailable);
        Assert.Equal(TargetAvailability.Missing, item.Availability);
        Assert.Equal(shortcut.TargetPath, item.TargetPath);
    }

    [Fact]
    public void Create_WhenLayoutCountDoesNotMatchTargetCount_ThrowsArgumentException()
    {
        var group = TestConfiguration.Group(
            Guid.NewGuid(),
            "Work",
            TestConfiguration.WindowsShortcut(Guid.NewGuid(), "One", order: 0),
            TestConfiguration.WindowsShortcut(
                Guid.NewGuid(),
                "Two",
                @"C:\Apps\Two.exe",
                order: 1));
        var layout = FanLayoutCalculator.Calculate(
            1,
            TaskbarEdge.Bottom,
            LabelDisplayMode.HoverOrFocus);

        var exception = Assert.Throws<ArgumentException>(
            () => FanPresentationBuilder.Create(
                TestConfiguration.V2(group),
                group.Id,
                layout,
                path => true));

        Assert.Equal("layout", exception.ParamName);
    }

    [Fact]
    public void Create_WhenGroupIsMissing_ThrowsKeyNotFoundException()
    {
        var configuration = TestConfiguration.V2(
            TestConfiguration.Group(Guid.NewGuid(), "Work"));
        var missingGroupId = Guid.Parse("D52F1E27-578A-4493-9F76-B6852170286F");

        var exception = Assert.Throws<KeyNotFoundException>(
            () => FanPresentationBuilder.Create(
                configuration,
                missingGroupId,
                FanLayoutCalculator.Calculate(
                    0,
                    TaskbarEdge.Bottom,
                    LabelDisplayMode.HoverOrFocus),
                path => true));

        Assert.Contains(missingGroupId.ToString(), exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Create_WhenTargetHasNoWindowsBinding_ThrowsInvalidOperationException()
    {
        var targetId = Guid.NewGuid();
        var shortcut = new AppShortcut(
            targetId,
            "Mac only",
            0,
            new TargetPlatformBindings(
                null,
                new MacOsTargetBinding("/Applications/Mac Only.app", "com.example.mac-only", null)));
        var group = TestConfiguration.Group(Guid.NewGuid(), "Work", shortcut);

        var exception = Assert.Throws<InvalidOperationException>(
            () => FanPresentationBuilder.Create(
                TestConfiguration.V2(group),
                group.Id,
                FanLayoutCalculator.Calculate(
                    1,
                    TaskbarEdge.Bottom,
                    LabelDisplayMode.HoverOrFocus),
                path => throw new Xunit.Sdk.XunitException("Path probe should not run.")));

        Assert.Contains(targetId.ToString(), exception.Message);
    }

    [Fact]
    public void Create_WhenTargetBindingsAreMissing_ThrowsInvalidOperationException()
    {
        var targetId = Guid.NewGuid();
        var shortcut = new AppShortcut(targetId, "Invalid", 0, null!);
        var group = TestConfiguration.Group(Guid.NewGuid(), "Work", shortcut);

        var exception = Assert.Throws<InvalidOperationException>(
            () => FanPresentationBuilder.Create(
                TestConfiguration.V2(group),
                group.Id,
                FanLayoutCalculator.Calculate(
                    1,
                    TaskbarEdge.Bottom,
                    LabelDisplayMode.HoverOrFocus),
                path => true));

        Assert.Contains(targetId.ToString(), exception.Message);
    }

    [Fact]
    public void Create_OrdersTargetsBySortOrderThenIdBeforePairingPlacements()
    {
        var firstById = TestConfiguration.WindowsShortcut(
            Guid.Parse("10000000-0000-0000-0000-000000000001"),
            "First",
            order: 0);
        var secondById = TestConfiguration.WindowsShortcut(
            Guid.Parse("20000000-0000-0000-0000-000000000001"),
            "Second",
            @"C:\Apps\Second.exe",
            order: 0);
        var laterByOrder = TestConfiguration.WindowsShortcut(
            Guid.Parse("00000000-0000-0000-0000-000000000001"),
            "Later",
            @"C:\Apps\Later.exe",
            order: 1);
        var group = TestConfiguration.Group(
            Guid.NewGuid(),
            "Work",
            0,
            laterByOrder,
            secondById,
            firstById);
        var layout = FanLayoutCalculator.Calculate(
            3,
            TaskbarEdge.Bottom,
            LabelDisplayMode.HoverOrFocus);

        var presentation = FanPresentationBuilder.Create(
            TestConfiguration.V2(group),
            group.Id,
            layout,
            path => true);

        Assert.Equal([firstById.Id, secondById.Id, laterByOrder.Id], presentation.Items.Select(item => item.Id));
        Assert.Equal(
            presentation.ItemPlacements,
            presentation.Items.Select(item => item.Placement));
    }

    [Fact]
    public void Create_SnapshotsPlacementAndItemCollectionsAsReadOnlyLists()
    {
        var shortcuts = new[]
        {
            TestConfiguration.WindowsShortcut(Guid.NewGuid(), "One", order: 0),
            TestConfiguration.WindowsShortcut(
                Guid.NewGuid(),
                "Two",
                @"C:\Apps\Two.exe",
                order: 1)
        };
        var group = TestConfiguration.Group(Guid.NewGuid(), "Work", 0, shortcuts);
        var calculated = FanLayoutCalculator.Calculate(
            2,
            TaskbarEdge.Bottom,
            LabelDisplayMode.HoverOrFocus);
        var sourcePlacements = calculated.Items.ToArray();
        var layout = calculated with { Items = sourcePlacements };

        var presentation = FanPresentationBuilder.Create(
            TestConfiguration.V2(group),
            group.Id,
            layout,
            path => true);
        var expectedFirstPlacement = sourcePlacements[0];
        var expectedFirstItem = presentation.Items[0];

        sourcePlacements[0] = sourcePlacements[1];
        shortcuts[0] = shortcuts[0] with { DisplayName = "Changed" };

        Assert.Equal(expectedFirstPlacement, presentation.ItemPlacements[0]);
        Assert.Equal("One", presentation.Items[0].DisplayName);

        var items = Assert.IsAssignableFrom<IList<FanItemPresentation>>(presentation.Items);
        var placements = Assert.IsAssignableFrom<IList<FanItemPlacement>>(presentation.ItemPlacements);
        Assert.Throws<NotSupportedException>(() =>
        {
            items[0] = expectedFirstItem;
        });
        Assert.Throws<NotSupportedException>(() =>
        {
            placements[0] = expectedFirstPlacement;
        });
    }

    [Fact]
    public void Constructor_SnapshotsMutableCollectionsAsReadOnlyLists()
    {
        var placement = new FanItemPlacement(0, 0, 0, 100, 32, 10, 20);
        var replacementPlacement = new FanItemPlacement(1, 0, 15, 110, 32, 30, 40);
        var item = new FanItemPresentation(
            Guid.NewGuid(),
            "Original",
            @"C:\Apps\Original.exe",
            TargetAvailability.Available,
            placement);
        var replacementItem = item with { DisplayName = "Replacement" };
        var items = new List<FanItemPresentation> { item };
        var placements = new List<FanItemPlacement> { placement };

        var presentation = new FanPresentation(
            Guid.NewGuid(),
            "Work",
            items,
            placements,
            LabelDisplayMode.HoverOrFocus,
            false);

        items[0] = replacementItem;
        items.Add(replacementItem);
        placements[0] = replacementPlacement;
        placements.Add(replacementPlacement);

        Assert.Equal(item, Assert.Single(presentation.Items));
        Assert.Equal(placement, Assert.Single(presentation.ItemPlacements));

        var exposedItems = Assert.IsAssignableFrom<IList<FanItemPresentation>>(presentation.Items);
        var exposedPlacements =
            Assert.IsAssignableFrom<IList<FanItemPlacement>>(presentation.ItemPlacements);
        Assert.Throws<NotSupportedException>(() => exposedItems[0] = replacementItem);
        Assert.Throws<NotSupportedException>(() => exposedPlacements[0] = replacementPlacement);
    }

    [Fact]
    public void With_CollectionReplacementsSnapshotMutableListsAsReadOnlyLists()
    {
        var originalPlacement = new FanItemPlacement(0, 0, 0, 100, 32, 10, 20);
        var replacementPlacement = new FanItemPlacement(1, 0, 15, 110, 32, 30, 40);
        var originalItem = new FanItemPresentation(
            Guid.NewGuid(),
            "Original",
            @"C:\Apps\Original.exe",
            TargetAvailability.Available,
            originalPlacement);
        var replacementItem = originalItem with
        {
            DisplayName = "Replacement",
            Placement = replacementPlacement
        };
        var items = new List<FanItemPresentation> { replacementItem };
        var placements = new List<FanItemPlacement> { replacementPlacement };
        var presentation = new FanPresentation(
            Guid.NewGuid(),
            "Work",
            [originalItem],
            [originalPlacement],
            LabelDisplayMode.HoverOrFocus,
            false);

        var updated = presentation with
        {
            Items = items,
            ItemPlacements = placements
        };
        items[0] = originalItem;
        items.Add(originalItem);
        placements[0] = originalPlacement;
        placements.Add(originalPlacement);

        Assert.Equal(replacementItem, Assert.Single(updated.Items));
        Assert.Equal(replacementPlacement, Assert.Single(updated.ItemPlacements));
        Assert.Equal(originalItem, Assert.Single(presentation.Items));
        Assert.Equal(originalPlacement, Assert.Single(presentation.ItemPlacements));
        Assert.IsType<System.Collections.ObjectModel.ReadOnlyCollection<FanItemPresentation>>(
            updated.Items);
        Assert.IsType<System.Collections.ObjectModel.ReadOnlyCollection<FanItemPlacement>>(
            updated.ItemPlacements);

        var exposedItems = Assert.IsAssignableFrom<IList<FanItemPresentation>>(updated.Items);
        var exposedPlacements =
            Assert.IsAssignableFrom<IList<FanItemPlacement>>(updated.ItemPlacements);
        Assert.Throws<NotSupportedException>(() => exposedItems[0] = originalItem);
        Assert.Throws<NotSupportedException>(
            () => exposedPlacements[0] = originalPlacement);
    }

    [Fact]
    public void FanPresentation_IndependentlyConstructedEquivalentSnapshotsAreEqual()
    {
        var groupId = Guid.NewGuid();
        var firstItemId = Guid.NewGuid();
        var secondItemId = Guid.NewGuid();
        var firstPlacement = new FanItemPlacement(0, 0, 0, 100, 32, 10, 20);
        var secondPlacement = new FanItemPlacement(1, 0, 15, 110, 32, 30, 40);

        FanItemPresentation CreateItem(
            Guid id,
            string displayName,
            string targetPath,
            FanItemPlacement placement) =>
            new(id, displayName, targetPath, TargetAvailability.Available, placement);

        var first = new FanPresentation(
            groupId,
            "Work",
            [
                CreateItem(firstItemId, "One", @"C:\Apps\One.exe", firstPlacement),
                CreateItem(secondItemId, "Two", @"C:\Apps\Two.exe", secondPlacement)
            ],
            [firstPlacement, secondPlacement],
            LabelDisplayMode.HoverOrFocus,
            true);
        var second = new FanPresentation(
            groupId,
            "Work",
            [
                CreateItem(firstItemId, "One", @"C:\Apps\One.exe", firstPlacement),
                CreateItem(secondItemId, "Two", @"C:\Apps\Two.exe", secondPlacement)
            ],
            [firstPlacement, secondPlacement],
            LabelDisplayMode.HoverOrFocus,
            true);
        var reversed = new FanPresentation(
            groupId,
            "Work",
            [second.Items[1], second.Items[0]],
            [firstPlacement, secondPlacement],
            LabelDisplayMode.HoverOrFocus,
            true);
        var changedScalar = second with { NoticeCardRequired = false };

        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, reversed);
        Assert.NotEqual(first, changedScalar);
    }

    [Fact]
    public void Constructor_WhenCollectionArgumentsAreNull_ThrowsArgumentNullException()
    {
        Assert.Equal(
            "Items",
            Assert.Throws<ArgumentNullException>(
                () => new FanPresentation(
                    Guid.NewGuid(),
                    "Work",
                    null!,
                    Array.Empty<FanItemPlacement>(),
                    LabelDisplayMode.HoverOrFocus,
                    false)).ParamName);
        Assert.Equal(
            "ItemPlacements",
            Assert.Throws<ArgumentNullException>(
                () => new FanPresentation(
                    Guid.NewGuid(),
                    "Work",
                    Array.Empty<FanItemPresentation>(),
                    null!,
                    LabelDisplayMode.HoverOrFocus,
                    false)).ParamName);
    }

    [Fact]
    public void CollectionInitSetters_WhenValueIsNull_ThrowArgumentNullException()
    {
        var presentation = new FanPresentation(
            Guid.NewGuid(),
            "Work",
            [],
            [],
            LabelDisplayMode.HoverOrFocus,
            false);

        Assert.Throws<ArgumentNullException>(
            () => _ = presentation with { Items = null! });
        Assert.Throws<ArgumentNullException>(
            () => _ = presentation with { ItemPlacements = null! });
    }

    [Fact]
    public void Create_WhenARequiredArgumentIsNull_ThrowsArgumentNullException()
    {
        var group = TestConfiguration.Group(Guid.NewGuid(), "Work");
        var configuration = TestConfiguration.V2(group);
        var layout = FanLayoutCalculator.Calculate(
            0,
            TaskbarEdge.Bottom,
            LabelDisplayMode.HoverOrFocus);

        Assert.Throws<ArgumentNullException>(
            () => FanPresentationBuilder.Create(null!, group.Id, layout, path => true));
        Assert.Throws<ArgumentNullException>(
            () => FanPresentationBuilder.Create(configuration, group.Id, null!, path => true));
        Assert.Throws<ArgumentNullException>(
            () => FanPresentationBuilder.Create(configuration, group.Id, layout, null!));
    }
}
