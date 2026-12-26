using Android.App;
using Android.Content;
using Android.OS;
using Android.Content.PM;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;

// Actualisation du catalogue depuis l'ordinateur, sur le réseau local seulement (voir Refresh/CatalogRefresh).
[assembly: UsesPermission(global::Android.Manifest.Permission.Internet)]

namespace Cinedex.Android;

[Activity(
    Label = "Cinedex",
    Theme = "@style/CinedexTheme",
    Icon = "@drawable/icon",
    MainLauncher = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode)]
public sealed class MainActivity : AvaloniaMainActivity
{
    /// <summary>Activité en cours, pour ouvrir l'appareil photo depuis la vue.</summary>
    internal static MainActivity? Current { get; private set; }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Current = this;
    }

    protected override void OnDestroy()
    {
        if (Current == this)
        {
            Current = null;
        }

        base.OnDestroy();
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        Scanning.BarcodeScanner.OnResult(requestCode, resultCode);
    }
}

/// <summary>Application Android : démarre Avalonia avec <see cref="App"/>.</summary>
[global::Android.App.Application]
public sealed class CinedexApplication(nint javaReference, JniHandleOwnership transfer) : AvaloniaAndroidApplication<App>(javaReference, transfer)
{
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder) =>
        base.CustomizeAppBuilder(builder).WithInterFont();
}
