using System.Reflection;
using System.Windows;

namespace NetCat.Tests;

/// <summary>
/// T10 Step-3 gap fix (test infrastructure) — restores WPF's once-per-AppDomain
/// application-package preload state that any Application shutdown destroys.
///
/// Mechanism (verified against the .NET 8 WindowsDesktop 8.0.34 WPF decompilation
/// and a temporary probe whose observations are recorded in task-10-report.md):
///  - Application's static constructor (ApplicationInit) preloads the "application:///"
///    package into the internal PreloadedPackages table — exactly once per AppDomain.
///  - Application.DoShutdown (reached via the public Shutdown() or the session-ending
///    WndProc path) calls PreloadedPackages.Clear() and nulls Current, but WPF itself
///    never resets the _appCreatedInThisAppDomain singleton flag. In this suite the
///    shutdown is triggered by PRODUCTION code: MainWindow.ExitAsync's finally block
///    calls Application.Current.Shutdown() (MainWindow.xaml.cs:1179), and
///    ReviewFakeUpdateTests invokes window.ExitAsync() directly. The fix-phase helper
///    ResetWpfApplicationSlot reset ONLY the flag — producing exactly the half-healed
///    state observed in full-suite runs #1/#2: construction succeeds (flag false) but
///    the theme load fails (package cleared), and the half-constructed app then
///    remains as Application.Current.
///  - A later cold path (Application.Current == null) then fails its theme load with
///    NotSupportedException "The URI prefix is not recognized." (the pack:// fallback
///    reaches WebRequest.Create and no WPF assembly ever registers a request prefix),
///    or hits MultiSingleton on construction. Observed in the full suite:
///    TrayInteractionTests.TraySingleLeftClickLazilyCreatesWindow failed at the theme
///    load; the following test then hung forever in Dispatcher.Invoke on the dead app.
///
/// Repair() restores the state ApplicationInit established: it re-adds the package if
/// missing (the same AddPackage call ApplicationInit makes) and resets the singleton
/// fields. Callers: the cold path of TrayInteractionTests.OnUi / TrayRecoveryTests.OnUi
/// (preventively, before constructing the app) and their cold-path failure handlers
/// (so a dead half-constructed app cannot become Application.Current and hang later
/// tests' warm-path Invoke).
///
/// Fail-soft: a reflection mismatch degrades to the pre-fix behavior, never worse.
/// Reflection targets are pinned to .NET 8 WPF internals (MS.Internal.IO.Packaging.PreloadedPackages,
/// MS.Internal.AppModel.ResourceContainer, Application._appInstance /
/// _appCreatedInThisAppDomain).
/// </summary>
internal static class WpfAppStateRepair
{
    internal static void Repair()
    {
        try
        {
            var appType = typeof(Application);
            appType.GetField("_appInstance", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, null);
            appType.GetField("_appCreatedInThisAppDomain", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, false);

            var preloaded = FindType("MS.Internal.IO.Packaging.PreloadedPackages", "PreloadedPackages");
            if (preloaded == null) return;
            var getPackage = preloaded.GetMethod("GetPackage", BindingFlags.NonPublic | BindingFlags.Static,
                binder: null, types: [typeof(Uri), typeof(bool).MakeByRefType()], modifiers: null);
            if (getPackage == null) return;
            var packageUri = new Uri("application:///");
            var args = new object?[] { packageUri, null };
            if (getPackage.Invoke(null, args) is not null) return; // package present — nothing to do
            var container = FindType("MS.Internal.AppModel.ResourceContainer", "ResourceContainer");
            if (container == null) return;
            var addPackage = preloaded.GetMethod("AddPackage", BindingFlags.NonPublic | BindingFlags.Static,
                binder: null, types: [typeof(Uri), typeof(System.IO.Packaging.Package), typeof(bool)], modifiers: null);
            addPackage?.Invoke(null, [packageUri, Activator.CreateInstance(container, nonPublic: true), true]);
        }
        catch
        {
            // Fail-soft — see remarks.
        }
    }

    private static Type? FindType(string fullName, string simpleName)
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            var t = asm.GetType(fullName);
            if (t != null) return t;
        }
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            var t = asm.GetTypes().FirstOrDefault(x => x.Name == simpleName);
            if (t != null) return t;
        }
        return null;
    }
}
