using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Docryx.AD.Desktop.Resources;
using Docryx.AD.Local;

namespace Docryx.AD.Desktop.ViewModels;

/// <summary>
/// Sign-in screen: client id and secret, or a PIN remembered on this computer (<see cref="LocalSignInStore"/>).
/// The host does the actual connection; this model only collects and remembers the credentials.
/// </summary>
public sealed partial class SignInViewModel : ObservableObject
{
    private readonly LocalSignInStore store;
    private readonly Func<Func<Task>, Task> run;
    private readonly Func<DocryxCredentials, Action, Task> connect;
    private readonly Action<string> report;
    private readonly Func<Task>? startDemo;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPin))]
    private string clientId;

    [ObservableProperty]
    private string clientSecret = string.Empty;

    [ObservableProperty]
    private string pin = string.Empty;

    [ObservableProperty]
    private string newPin = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPin))]
    private int pinVersion;

    /// <summary>Creates the model.</summary>
    /// <param name="title">Heading of the screen (application name).</param>
    /// <param name="store">Remembered user and PIN on this computer.</param>
    /// <param name="run">Runs an action and reports its errors (the host's error handling).</param>
    /// <param name="connect">
    /// Authenticates the credentials and starts the application. It must call the given action right
    /// after the credentials were accepted, before loading anything else, so the user and the PIN are
    /// remembered even when the application then fails to load its data.
    /// </param>
    /// <param name="report">Shows a message to the user (status bar).</param>
    /// <param name="startDemo">Starts the offline demo; null hides the button.</param>
    public SignInViewModel(
        string title,
        LocalSignInStore store,
        Func<Func<Task>, Task> run,
        Func<DocryxCredentials, Action, Task> connect,
        Action<string> report,
        Func<Task>? startDemo = null)
    {
        Title = title;
        this.store = store;
        this.run = run;
        this.connect = connect;
        this.report = report;
        this.startDemo = startDemo;
        clientId = store.LastClientId ?? string.Empty;
    }

    /// <summary>Heading of the screen.</summary>
    public string Title { get; }

    /// <summary>Whether the typed client can sign in with a PIN on this computer.</summary>
    public bool HasPin => PinVersion >= 0 && store.HasPin(ClientId);

    /// <summary>Whether the offline demo is offered.</summary>
    public bool CanStartDemo => startDemo is not null;

    [RelayCommand]
    private Task SignInAsync() => run(async () =>
    {
        if (NewPin.Length > 0 && !LocalSignInStore.IsValidPin(NewPin))
        {
            report(AdStrings.Pin_Invalid);
            return;
        }

        var credentials = new DocryxCredentials(ClientId.Trim(), ClientSecret);
        var pinToSet = NewPin;
        await connect(credentials, () =>
        {
            store.Remember(credentials.ClientId);
            if (pinToSet.Length > 0)
            {
                store.SetPin(credentials.ClientId, credentials.ClientSecret, pinToSet);
            }

            ClearSecrets();
        });
    });

    [RelayCommand]
    private Task SignInWithPinAsync() => run(async () =>
    {
        DocryxCredentials credentials;
        try
        {
            credentials = store.Unlock(ClientId, Pin);
        }
        catch (WrongPinException ex)
        {
            Pin = string.Empty;
            PinVersion++;
            report(ex.RemainingAttempts > 0
                ? string.Format(CultureInfo.CurrentCulture, AdStrings.Pin_Wrong, ex.RemainingAttempts)
                : AdStrings.Pin_Removed);
            return;
        }

        await connect(credentials, () =>
        {
            store.Remember(credentials.ClientId);
            ClearSecrets();
        });
    });

    [RelayCommand]
    private void ForgetPin()
    {
        store.ForgetPin();
        Pin = string.Empty;
        PinVersion++;
        report(AdStrings.Pin_Forgotten);
    }

    [RelayCommand]
    private Task StartDemoAsync() => startDemo is null ? Task.CompletedTask : run(startDemo);

    /// <summary>Forgets the typed secret and PINs (after sign-in).</summary>
    public void ClearSecrets() => ClientSecret = Pin = NewPin = string.Empty;
}
