using System.Collections.Specialized;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using AudioRouter.Desktop.ViewModel;

namespace AudioRouter.Desktop.Views;

public partial class MainWindow : Window
{
    private const string ProcessDataFormat = "AudioRouter.ProcessKey";

    private static readonly Brush InputConnectionBrush = FrozenGradient("#38BDF8", "#818CF8");
    private static readonly Brush OutputConnectionBrush = FrozenGradient("#A78BFA", "#34D399");

    private bool _redrawPending;
    private string? _lastSignature;
    private MainViewModel? _viewModel;

    private ProcessItemViewModel? _mouseDownProcess;
    private ItemsControl? _dragSourceControl;
    private InputDeviceItemViewModel? _dropTargetInput;
    private Point _dragStartPoint;
    private bool _isDragging;

    public MainWindow()
    {
        InitializeComponent();

        SourceInitialized += OnSourceInitialized;
        DataContextChanged += OnDataContextChanged;
        LayoutUpdated += OnLayoutUpdated;
        InputScrollViewer.ScrollChanged += OnScrollChanged;
        ProcessesScrollViewer.ScrollChanged += OnScrollChanged;
        OutputScrollViewer.ScrollChanged += OnScrollChanged;

        ProcessesControl.PreviewMouseLeftButtonDown += OnProcessMouseDown;
        InactiveProcessesControl.PreviewMouseLeftButtonDown += OnProcessMouseDown;
        PreviewMouseMove += OnWindowPreviewMouseMove;

        OutputDevicesControl.DragEnter += OnOutputDragOver;
        OutputDevicesControl.DragOver += OnOutputDragOver;
        OutputDevicesControl.DragLeave += OnOutputDragLeave;
        OutputDevicesControl.Drop += OnOutputDrop;

        InputDevicesControl.DragEnter += OnInputDragOver;
        InputDevicesControl.DragOver += OnInputDragOver;
        InputDevicesControl.DragLeave += OnInputDragLeave;
        InputDevicesControl.Drop += OnInputDrop;
    }

    private static Brush FrozenGradient(string from, string to)
    {
        var brush = new LinearGradientBrush(
            (Color)ColorConverter.ConvertFromString(from),
            (Color)ColorConverter.ConvertFromString(to),
            0);
        brush.Freeze();
        return brush;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        // Esquinas redondeadas y marco oscuro nativo en Windows 11.
        try
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero) return;

            const int DwmwaUseImmersiveDarkMode = 20;
            const int DwmwaWindowCornerPreference = 33;
            var dark = 1;
            var round = 2;
            _ = DwmSetWindowAttribute(handle, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));
            _ = DwmSetWindowAttribute(handle, DwmwaWindowCornerPreference, ref round, sizeof(int));

            // Con WindowChrome el maximizado puede invadir la barra de tareas;
            // WM_GETMINMAXINFO acota el tamaño máximo al área de trabajo del
            // monitor (sin la barra de tareas ni otros elementos reservados).
            HwndSource.FromHwnd(handle)?.AddHook(WndProc);
        }
        catch
        {
            // En versiones antiguas de Windows el atributo no existe.
        }
    }

    private const int WM_GETMINMAXINFO = 0x0024;
    private const uint MONITOR_DEFAULTTONEAREST = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int x; public int y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int left; public int top; public int right; public int bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpMonitorInfo);

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_GETMINMAXINFO)
        {
            try
            {
                var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
                if (monitor != IntPtr.Zero)
                {
                    var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                    if (GetMonitorInfo(monitor, ref info))
                    {
                        var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
                        mmi.ptMaxPosition = new POINT
                        {
                            x = Math.Abs(info.rcWork.left - info.rcMonitor.left),
                            y = Math.Abs(info.rcWork.top - info.rcMonitor.top)
                        };
                        mmi.ptMaxSize = new POINT
                        {
                            x = Math.Abs(info.rcWork.right - info.rcWork.left),
                            y = Math.Abs(info.rcWork.bottom - info.rcWork.top)
                        };
                        Marshal.StructureToPtr(mmi, lParam, false);
                        handled = true;
                    }
                }
            }
            catch
            {
                // defensa: si algo falla, WPF/Windows usan su valor por defecto
            }
        }

        return IntPtr.Zero;
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e)
        => WindowState = WindowState.Minimized;

    private void OnMaximizeClick(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;

    private void OnCloseClick(object sender, RoutedEventArgs e)
        => Close();

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int attribute,
        ref int attributeValue,
        int attributeSize);

    #region Drag and drop

    private static T? FindItem<T>(object? source) where T : class
    {
        var current = source as DependencyObject;
        while (current is not null)
        {
            if (current is FrameworkElement element && element.DataContext is T item)
                return item;
            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }

    private void OnProcessMouseDown(object sender, MouseButtonEventArgs e)
    {
        var item = FindItem<ProcessItemViewModel>(e.OriginalSource);
        if (item is null || _viewModel is null) return;

        _viewModel.SelectedProcess = item;
        ScheduleRedraw();

        // El slider de volumen y el botón de mute de la tarjeta consumen el
        // arrastre: no deben iniciar un drag & drop del proceso.
        if (item.CanRoute && !IsInsideSlider(e.OriginalSource))
        {
            _mouseDownProcess = item;
            _dragSourceControl = sender as ItemsControl;
            _dragStartPoint = e.GetPosition(this);
        }
    }

    private static bool IsInsideSlider(object? source)
    {
        var current = source as DependencyObject;
        while (current is not null)
        {
            // Slider de volumen o botón de mute (ButtonBase cubre ToggleButton).
            if (current is Slider or ButtonBase) return true;
            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }

    private void OnWindowPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_mouseDownProcess is null || _isDragging || _viewModel is null) return;
        if (e.LeftButton != MouseButtonState.Pressed) return;

        var position = e.GetPosition(this);
        if (Math.Abs(position.X - _dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(position.Y - _dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        var process = _mouseDownProcess;
        _isDragging = true;
        _viewModel.DraggingProcess = process;
        _viewModel.SelectedProcess = process;
        ScheduleRedraw();

        try
        {
            var data = new DataObject(ProcessDataFormat, process.Key);
            DragDrop.DoDragDrop((UIElement?)_dragSourceControl ?? ProcessesControl, data, DragDropEffects.Move);
        }
        catch
        {
            // Cancelación del arrastre: se limpia abajo igualmente.
        }
        finally
        {
            _viewModel.DraggingProcess = null;
            _viewModel.DropTargetOutput = null;
            _isDragging = false;
            _mouseDownProcess = null;
            _dragSourceControl = null;
            ScheduleRedraw();
        }
    }

    private void OnOutputDragOver(object sender, DragEventArgs e)
    {
        if (_viewModel is null) return;

        var output = FindItem<OutputDeviceItemViewModel>(e.OriginalSource);
        var canDrop = output?.IsAvailable == true && e.Data.GetDataPresent(ProcessDataFormat);

        _viewModel.DropTargetOutput = canDrop ? output : null;
        e.Effects = canDrop ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
        ScheduleRedraw();
    }

    private void OnOutputDragLeave(object sender, DragEventArgs e)
    {
        if (_viewModel is null) return;
        _viewModel.DropTargetOutput = null;
        ScheduleRedraw();
    }

    private void OnOutputDrop(object sender, DragEventArgs e)
    {
        var output = FindItem<OutputDeviceItemViewModel>(e.OriginalSource);
        var processKey = e.Data.GetData(ProcessDataFormat) as string;

        if (_viewModel is not null && output?.IsAvailable == true && processKey is not null)
        {
            var process = _viewModel.Processes.FirstOrDefault(p => p.Key == processKey)
                ?? _viewModel.InactiveProcesses.FirstOrDefault(p => p.Key == processKey);
            if (process is not null)
                _viewModel.AssignOutput(process, output);
        }

        if (_viewModel is not null)
            _viewModel.DropTargetOutput = null;

        e.Handled = true;
        ScheduleRedraw();
    }

    // Drop sobre una entrada virtual (p. ej. "CABLE Output" de VB-CABLE): el
    // proceso se enruta a su lado de reproducción emparejado ("CABLE Input"),
    // así las apps que escuchan ese micrófono virtual perciben su audio.
    private void ClearInputDropTarget()
    {
        if (_dropTargetInput is not null)
        {
            _dropTargetInput.IsDropTarget = false;
            _dropTargetInput = null;
        }
    }

    private void OnInputDragOver(object sender, DragEventArgs e)
    {
        if (_viewModel is null) return;

        var input = FindItem<InputDeviceItemViewModel>(e.OriginalSource);
        var playback = input is not null
            ? _viewModel.FindVirtualMicPlayback(input.FriendlyName)
            : null;
        var canDrop = playback is not null && e.Data.GetDataPresent(ProcessDataFormat);

        ClearInputDropTarget();
        if (canDrop)
        {
            _dropTargetInput = input;
            input!.IsDropTarget = true;
            // Resalta también el lado de reproducción y la línea punteada.
            _viewModel.DropTargetOutput = playback;
        }
        else
        {
            _viewModel.DropTargetOutput = null;
        }

        e.Effects = canDrop ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
        ScheduleRedraw();
    }

    private void OnInputDragLeave(object sender, DragEventArgs e)
    {
        if (_viewModel is null) return;
        ClearInputDropTarget();
        _viewModel.DropTargetOutput = null;
        ScheduleRedraw();
    }

    private void OnInputDrop(object sender, DragEventArgs e)
    {
        var input = FindItem<InputDeviceItemViewModel>(e.OriginalSource);
        var playback = input is not null && _viewModel is not null
            ? _viewModel.FindVirtualMicPlayback(input.FriendlyName)
            : null;
        var processKey = e.Data.GetData(ProcessDataFormat) as string;

        if (_viewModel is not null && playback is not null && processKey is not null)
        {
            var process = _viewModel.Processes.FirstOrDefault(p => p.Key == processKey)
                ?? _viewModel.InactiveProcesses.FirstOrDefault(p => p.Key == processKey);
            if (process is not null)
                _viewModel.AssignOutput(process, playback);
        }
        else if (_viewModel is not null)
        {
            _viewModel.RouteStatusMessage =
                "That input is not a virtual microphone. Install a virtual cable (e.g. VB-CABLE) to route a process into a listening app's microphone.";
        }

        ClearInputDropTarget();
        if (_viewModel is not null)
            _viewModel.DropTargetOutput = null;

        e.Handled = true;
        ScheduleRedraw();
    }

    #endregion

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.Connections.CollectionChanged -= OnConnectionsChanged;
            _viewModel.Processes.CollectionChanged -= OnConnectionsChanged;
            _viewModel.InactiveProcesses.CollectionChanged -= OnConnectionsChanged;
        }

        _viewModel = e.NewValue as MainViewModel;

        if (_viewModel is not null)
        {
            _viewModel.Connections.CollectionChanged += OnConnectionsChanged;
            _viewModel.Processes.CollectionChanged += OnConnectionsChanged;
            _viewModel.InactiveProcesses.CollectionChanged += OnConnectionsChanged;
        }

        ScheduleRedraw();
    }

    private void OnConnectionsChanged(object? sender, NotifyCollectionChangedEventArgs e)
        => ScheduleRedraw();

    private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
        => ScheduleRedraw();

    private void OnLayoutUpdated(object? sender, EventArgs e)
        => ScheduleRedraw();

    /// <summary>
    /// Redibujo diferido y coalescido: las emisiones del ViewModel llegan en
    /// ráfagas (~100 ms) y el layout puede no estar listo al instante.
    /// El callback corre en prioridad Background, tras el pase de layout.
    /// Solo se dibujan las líneas del proceso seleccionado/arrastrado.
    /// </summary>
    private void ScheduleRedraw()
    {
        if (_redrawPending) return;
        _redrawPending = true;

        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _redrawPending = false;
            RedrawConnections();
        });
    }

    private void RedrawConnections()
    {
        if (_viewModel is null)
        {
            ConnectionsCanvas.Children.Clear();
            _lastSignature = null;
            return;
        }

        var activeProcess = _viewModel.DraggingProcess ?? _viewModel.SelectedProcess;

        // Defensa contra líneas fantasma: si el proceso ya no está en ninguna
        // lista (sesión desaparecida), no se dibuja nada aunque la selección
        // aún apunte a la instancia retirada.
        if (activeProcess is not null
            && !_viewModel.Processes.Contains(activeProcess)
            && !_viewModel.InactiveProcesses.Contains(activeProcess))
        {
            activeProcess = null;
        }

        var segments = new List<(RoutingConnection? Connection, Point Start, Point End, bool IsPreview, bool IsFocused)>();
        var signature = new StringBuilder();

        void TryAddSegment(RoutingConnection? connection, ItemsControl sourceControl, object sourceItem,
            ItemsControl targetControl, object targetItem, bool isPreview)
        {
            var sourceElement = FindContainer(sourceControl, sourceItem);
            var targetElement = FindContainer(targetControl, targetItem);
            if (sourceElement is null || targetElement is null) return;

            var start = GetAnchorPoint(sourceElement, rightSide: true);
            var end = GetAnchorPoint(targetElement, rightSide: false);
            if (start is null || end is null) return;

            // Si alguna tarjeta está fuera del viewport de su columna (scroll),
            // su línea cruzaría toda la ventana: se oculta hasta que vuelve a verse.
            if (!IsWithinCanvas(start.Value) || !IsWithinCanvas(end.Value)) return;

            var isFocused = isPreview
                || (connection is not null && activeProcess is not null && connection.ProcessKey == activeProcess.Key);

            segments.Add((connection, start.Value, end.Value, isPreview, isFocused));
            signature.Append(connection?.Key ?? "preview")
                .Append(isFocused ? '*' : 'o')
                .Append('@')
                .Append(start.Value.X.ToString("F1", CultureInfo.InvariantCulture)).Append(',')
                .Append(start.Value.Y.ToString("F1", CultureInfo.InvariantCulture)).Append('>')
                .Append(end.Value.X.ToString("F1", CultureInfo.InvariantCulture)).Append(',')
                .Append(end.Value.Y.ToString("F1", CultureInfo.InvariantCulture)).Append(';');
        }

        // Líneas de TODAS las sesiones activas: las del proceso en focus
        // (seleccionado/arrastrado) fuertes con puntos; las demás sesiones vivas
        // finas y tenues, visibles directamente sin tener que seleccionarlas.
        // Solo sesiones Active: una inactiva/expirada puede existir en un
        // dispositivo sin sonar; dibujarla confundía porque parecía una ruta
        // viva. Su destino se sigue viendo en los chips INPUT/OUTPUT.
        foreach (var connection in _viewModel.Connections)
        {
            if (!connection.IsActive) continue;

            var processItem = connection.IsOutput ? connection.SourceItem : connection.TargetItem;
            var processControl = processItem is ProcessItemViewModel process
                && !_viewModel.Processes.Contains(process)
                ? InactiveProcessesControl
                : ProcessesControl;

            if (connection.IsOutput)
                TryAddSegment(connection, processControl, connection.SourceItem,
                    OutputDevicesControl, connection.TargetItem, isPreview: false);
            else
                TryAddSegment(connection, InputDevicesControl, connection.SourceItem,
                    processControl, connection.TargetItem, isPreview: false);
        }

        if (activeProcess is not null)
        {
            var processControl = _viewModel.Processes.Contains(activeProcess)
                ? ProcessesControl
                : InactiveProcessesControl;

            // Línea punteada hacia el destino bajo el cursor durante el arrastre.
            var dropTarget = _viewModel.DropTargetOutput;
            if (_viewModel.DraggingProcess is not null && dropTarget is not null)
            {
                var alreadyDrawn = segments.Any(s =>
                    s.IsFocused && !s.IsPreview && s.Connection?.IsOutput == true
                    && ReferenceEquals(s.Connection.TargetItem, dropTarget));

                if (!alreadyDrawn)
                {
                    TryAddSegment(null, processControl, activeProcess,
                        OutputDevicesControl, dropTarget, isPreview: true);
                }
            }
        }

        var newSignature = signature.ToString();

        // Si nada ha cambiado no se toca el Canvas: redibujar dispararía otro
        // pase de layout (LayoutUpdated) y entraría en bucle.
        if (newSignature == _lastSignature) return;
        _lastSignature = newSignature;

        ConnectionsCanvas.Children.Clear();

        foreach (var (connection, start, end, isPreview, isFocused) in segments)
        {
            var isOutputSide = isPreview || connection?.IsOutput == true;
            var brush = isOutputSide ? OutputConnectionBrush : InputConnectionBrush;

            var path = new Path
            {
                Stroke = brush,
                StrokeThickness = isPreview ? 2.2 : isFocused
                    ? (isOutputSide ? 2.4 : 2.0)
                    : 1.15,
                Opacity = isPreview ? 0.95 : isFocused
                    ? (isOutputSide ? 0.9 : 0.75)
                    : (isOutputSide ? 0.32 : 0.26),
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeDashArray = isPreview ? new DoubleCollection { 4, 3 } : null,
                Data = CreateCurveGeometry(start, end),
                IsHitTestVisible = false
            };
            ConnectionsCanvas.Children.Add(path);

            // Puntos de extremo solo en focus: en las tenues saturarían el grafo.
            if (isFocused)
            {
                AddEndpointDot(start, brush);
                AddEndpointDot(end, brush);
            }
        }
    }

    private static PathGeometry CreateCurveGeometry(Point start, Point end)
    {
        var dx = Math.Max(24d, Math.Abs(end.X - start.X) * 0.5);
        var geometry = new PathGeometry();
        var figure = new PathFigure { StartPoint = start };

        figure.Segments.Add(new BezierSegment(
            new Point(start.X + dx, start.Y),
            new Point(end.X - dx, end.Y),
            end,
            isStroked: true));

        geometry.Figures.Add(figure);
        return geometry;
    }

    private void AddEndpointDot(Point center, Brush brush)
    {
        var dot = new Ellipse
        {
            Width = 6,
            Height = 6,
            Fill = brush,
            Opacity = 0.9,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(dot, center.X - dot.Width / 2);
        Canvas.SetTop(dot, center.Y - dot.Height / 2);
        ConnectionsCanvas.Children.Add(dot);
    }

    private static FrameworkElement? FindContainer(ItemsControl control, object item)
        => control.ItemContainerGenerator.ContainerFromItem(item) as FrameworkElement;

    private bool IsWithinCanvas(Point point)
        => point.X >= -1 && point.X <= ConnectionsCanvas.ActualWidth + 1
        && point.Y >= -1 && point.Y <= ConnectionsCanvas.ActualHeight + 1;

    private Point? GetAnchorPoint(FrameworkElement element, bool rightSide)
    {
        try
        {
            var local = new Point(rightSide ? element.ActualWidth : 0, element.ActualHeight / 2);
            // TransformToVisual (no TransformToAncestor): el Canvas es un
            // hermano de las tarjetas, no un ancestro de ellas.
            var origin = element.TransformToVisual(ConnectionsCanvas).Transform(local);
            return origin;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
