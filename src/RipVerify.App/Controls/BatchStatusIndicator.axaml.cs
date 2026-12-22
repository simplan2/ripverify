using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.Threading;
using RipVerify.App.Converters;
using RipVerify.App.Styles;
using RipVerify.Core.Models;

namespace RipVerify.App.Controls;

public partial class BatchStatusIndicator : UserControl
{
    private static IBrush AccentBrush => AppBrushes.Accent;
    private static IBrush DangerBrush => AppBrushes.Danger;

    public static readonly StyledProperty<BatchItemState> StateProperty =
        AvaloniaProperty.Register<BatchStatusIndicator, BatchItemState>(nameof(State), BatchItemState.Pending);

    public static readonly StyledProperty<VerificationResult?> ResultProperty =
        AvaloniaProperty.Register<BatchStatusIndicator, VerificationResult?>(nameof(Result));

    public static readonly StyledProperty<bool> IsCancellingProperty =
        AvaloniaProperty.Register<BatchStatusIndicator, bool>(nameof(IsCancelling));

    private readonly Grid _spinnerHost;
    private readonly Arc _spinnerStroke;
    private readonly Ellipse _statusRing;
    private readonly Viewbox _pendingIcon;
    private readonly Viewbox _completedVerifiedIcon;
    private readonly Avalonia.Controls.Shapes.Path _completedVerifiedPath;
    private readonly Viewbox _completedMismatchIcon;
    private readonly Viewbox _completedNotFoundIcon;
    private readonly Viewbox _completedNoDataIcon;
    private readonly Viewbox _incompleteIcon;
    private readonly Viewbox _failedIcon;
    private readonly Viewbox _cancelledIcon;
    private readonly RotateTransform _rotateTransform;
    private readonly DispatcherTimer _timer;

    public BatchStatusIndicator()
    {
        InitializeComponent();

        _spinnerHost = this.FindControl<Grid>("SpinnerHost")!;
        _spinnerStroke = this.FindControl<Arc>("SpinnerStroke")!;
        _statusRing = this.FindControl<Ellipse>("StatusRing")!;
        _pendingIcon = this.FindControl<Viewbox>("PendingIcon")!;
        _completedVerifiedIcon = this.FindControl<Viewbox>("CompletedVerifiedIcon")!;
        _completedVerifiedPath = this.FindControl<Avalonia.Controls.Shapes.Path>("CompletedVerifiedPath")!;
        _completedMismatchIcon = this.FindControl<Viewbox>("CompletedMismatchIcon")!;
        _completedNotFoundIcon = this.FindControl<Viewbox>("CompletedNotFoundIcon")!;
        _completedNoDataIcon = this.FindControl<Viewbox>("CompletedNoDataIcon")!;
        _incompleteIcon = this.FindControl<Viewbox>("IncompleteIcon")!;
        _failedIcon = this.FindControl<Viewbox>("FailedIcon")!;
        _cancelledIcon = this.FindControl<Viewbox>("CancelledIcon")!;

        _rotateTransform = (RotateTransform)_spinnerHost.RenderTransform!;
        _rotateTransform.CenterX = 14;
        _rotateTransform.CenterY = 14;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += OnTimerTick;

        UpdateStatus(State);
    }

    public BatchItemState State { get => GetValue(StateProperty); set => SetValue(StateProperty, value); }
    public VerificationResult? Result { get => GetValue(ResultProperty); set => SetValue(ResultProperty, value); }
    public bool IsCancelling { get => GetValue(IsCancellingProperty); set => SetValue(IsCancellingProperty, value); }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        _rotateTransform.Angle = (_rotateTransform.Angle + 8) % 360;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == StateProperty || change.Property == ResultProperty || change.Property == IsCancellingProperty)
        {
            UpdateStatus(State);
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdateStatus(State);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _timer.Stop();
        base.OnDetachedFromVisualTree(e);
    }

    private void UpdateStatus(BatchItemState status)
    {
        var isActive = status is BatchItemState.Scanning or BatchItemState.FixingCue or BatchItemState.VerifyingCueTools;
        var outcome = VerificationPresentation.Overall(Result);

        SetVisible(_spinnerHost, isActive);
        SetVisible(_statusRing, isActive);
        SetVisible(_pendingIcon, status == BatchItemState.Pending);
        var isVerified = status == BatchItemState.Completed && outcome == VerificationOutcome.Verified;
        SetVisible(_completedVerifiedIcon, isVerified);
        if (isVerified && Result is not null)
        {
            var verifiedBrush = VerificationPresentation.BrushForVerifiedOutcome(Result);
            if (!ReferenceEquals(_completedVerifiedPath.Stroke, verifiedBrush)) _completedVerifiedPath.Stroke = verifiedBrush;
        }
        SetVisible(_completedMismatchIcon, status == BatchItemState.Completed && outcome is VerificationOutcome.Mismatch or VerificationOutcome.Partial);
        SetVisible(_completedNotFoundIcon, status == BatchItemState.Completed && outcome == VerificationOutcome.NotFound);
        SetVisible(_completedNoDataIcon, status == BatchItemState.Completed && outcome == VerificationOutcome.NoData);
        SetVisible(_incompleteIcon, status == BatchItemState.Incomplete);
        SetVisible(_failedIcon, status == BatchItemState.Failed);
        SetVisible(_cancelledIcon, status == BatchItemState.Cancelled);

        if (isActive)
        {
            var ring = AppBrushes.Get("RvRingTrackBrush");
            if (!ReferenceEquals(_statusRing.Stroke, ring)) _statusRing.Stroke = ring;
            var stroke = IsCancelling ? DangerBrush : AccentBrush;
            if (!ReferenceEquals(_spinnerStroke.Stroke, stroke)) _spinnerStroke.Stroke = stroke;
            if (!_timer.IsEnabled) _timer.Start();
        }
        else
        {
            if (_timer.IsEnabled) _timer.Stop();
            if (_rotateTransform.Angle != 0) _rotateTransform.Angle = 0;
        }
    }

    private static void SetVisible(Control control, bool visible)
    {
        if (control.IsVisible != visible) control.IsVisible = visible;
    }

}
