using NAPS2.Update.OpenScan;

namespace NAPS2.EtoForms.Notifications;

public class OpenScanUpdateNotification : NotificationModel
{
    public OpenScanUpdateNotification(OpenScanUpdate update, Action openUpdates)
    {
        Update = update;
        OpenUpdates = openUpdates;
    }

    public OpenScanUpdate Update { get; }
    public Action OpenUpdates { get; }

    public override NotificationView CreateView() => new OpenScanUpdateNotificationView(this);
}

public class OpenScanUpdateNotificationView : LinkNotificationView
{
    private readonly Action _openUpdates;

    public OpenScanUpdateNotificationView(OpenScanUpdateNotification model)
        : base(model, "Update available", $"Version {model.Update.Version} — view update", null, null)
    {
        _openUpdates = model.OpenUpdates;
        HideTimeout = HIDE_LONG;
    }

    protected override void LinkClick()
    {
        Manager!.Hide(Model);
        _openUpdates();
    }
}
