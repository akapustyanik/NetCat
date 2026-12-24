using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using NetCat.Core;
using NetCat.UI;
using Xunit;

namespace NetCat.Tests;

public sealed partial class Candidate32UiAuditTests
{
    private static ListBox BindRules(MainViewModel vm)
    {
        var list = new ListBox { ItemsSource = vm.Rules };
        list.SetBinding(ListBox.SelectedItemProperty, new Binding(nameof(MainViewModel.SelectedRule))
            { Source = vm, Mode = BindingMode.TwoWay });
        return list;
    }

    private static AppSettings RuleSelectionSettings() => new() { Rules =
        Enumerable.Range(0, 4).Select(i => new RoutingRule { Value = $"site{i}.example" }).ToList() };

    [Fact]
    public Task RuleSelectionSurvivesRepeatedMovesAndAutomaticCommits() => Sta.Run(async () =>
    {
        var store = new SettingsStore(root);
        await store.SaveAsync(RuleSelectionSettings());
        using var vm = new MainViewModel(store, store.Load());
        var list = BindRules(vm);
        list.SelectedItem = vm.Rules[2];
        var id = vm.SelectedRule!.Id;
        foreach (var index in new[] { 1, 0, 1, 2, 3 })
        {
            var selected = Assert.IsType<RoutingRule>(list.SelectedItem);
            vm.Rules.Move(vm.Rules.IndexOf(selected), index);
            await vm.PendingRoutes;
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(id, Assert.IsType<RoutingRule>(list.SelectedItem).Id);
            Assert.Same(vm.Rules[index], list.SelectedItem);
            Assert.Same(list.SelectedItem, vm.SelectedRule);
            Assert.Equal(id, store.Load().Rules[index].Id);
        }
        BindingOperations.ClearAllBindings(list);
    });

    [Fact]
    public Task RuleSelectionUsesCurrentObjectAfterSnapshotReplacement() => Sta.Run(async () =>
    {
        var store = new SettingsStore(root);
        await store.SaveAsync(RuleSelectionSettings());
        using var vm = new MainViewModel(store, store.Load());
        var list = BindRules(vm);
        list.SelectedItem = vm.Rules[1];
        var prior = vm.SelectedRule!;
        await vm.UpdateSettingsAsync(settings => settings.Rules.Single(r => r.Id == prior.Id).Value = "edited.example");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        var current = Assert.IsType<RoutingRule>(list.SelectedItem);
        Assert.NotSame(prior, current);
        Assert.Equal(prior.Id, current.Id);
        Assert.Equal("edited.example", current.Value);
        Assert.Same(vm.Rules[1], vm.SelectedRule);
        BindingOperations.ClearAllBindings(list);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task RuleSelectionDoesNotReturnAfterDeletionOrExplicitDeselection(bool delete) => Sta.Run(async () =>
    {
        var store = new SettingsStore(root);
        await store.SaveAsync(RuleSelectionSettings());
        using var vm = new MainViewModel(store, store.Load());
        var list = BindRules(vm);
        list.SelectedItem = vm.Rules[1];
        if (delete) { vm.Rules.Remove(vm.SelectedRule!); await vm.PendingRoutes; }
        else list.SelectedItem = null;
        await vm.UpdateSettingsAsync(settings => settings.TestTimeoutSeconds = 17);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Assert.Null(list.SelectedItem);
        Assert.Null(vm.SelectedRule);
        BindingOperations.ClearAllBindings(list);
    });
}
