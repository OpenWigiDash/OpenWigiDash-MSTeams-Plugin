using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace OpenWigiDash.MSTeams.Teams;

/// <summary>
/// Teams de verdade, por UI Automation. O novo Teams é Chromium (WebView2): a árvore de acessibilidade só existe
/// depois que alguém pede (WM_GETOBJECT) e demora um pouco para montar, então cada janela nova é "cutucada" e
/// procurada de novo por alguns segundos. Os cliques são mensagens postadas na janela do Chromium: não trazem o
/// Teams para frente nem mexem no mouse (testado com o Teams atrás de outra janela e minimizado).
/// Ideia dos cliques postados e dos ids: github.com/danswett/streamdeck-teams-control (MIT).
/// </summary>
internal sealed class UiaTeamsDriver : ITeamsDriver
{
    private const string ProcessName = "ms-teams";

    /// <summary>Janelinhas de aviso: título "Microsoft Teams", pequenas, no canto da tela.</summary>
    private const string ToastTitle = "Microsoft Teams";
    private const int ToastMaxWidth = 600;
    private const int ToastMaxHeight = 450;

    private static readonly TimeSpan PidRefresh = TimeSpan.FromSeconds(3);

    /// <summary>Janela nova ou com título novo: procura a reunião com frequência; depois, de vez em quando.</summary>
    private static readonly TimeSpan YoungWindow = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan YoungRecheck = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan OldRecheck = TimeSpan.FromSeconds(10);

    private readonly Dictionary<nint, WindowInfo> _windows = [];
    private readonly Dictionary<nint, ToastSnapshot> _toasts = [];
    private HashSet<uint> _pids = [];
    private DateTime _pidsAt = DateTime.MinValue;

    public TeamsSnapshot Poll()
    {
        var now = DateTime.UtcNow;
        if (now - _pidsAt > PidRefresh || _pids.Count == 0)
        {
            _pids = TeamsPids();
            _pidsAt = now;
        }
        if (_pids.Count == 0)
        {
            _windows.Clear();
            _toasts.Clear();
            return TeamsSnapshot.Closed;
        }

        var tops = TopWindows(_pids);
        foreach (var gone in _windows.Keys.Except(tops).ToList())
            _windows.Remove(gone);
        foreach (var gone in _toasts.Keys.Except(tops).ToList())
            _toasts.Remove(gone);

        var toasts = new List<ToastSnapshot>();
        foreach (var handle in tops)
        {
            var title = Native.TitleOf(handle);
            var size = Native.SizeOf(handle);
            if (title == ToastTitle && size.Width <= ToastMaxWidth && size.Height <= ToastMaxHeight)
            {
                toasts.Add(ReadToast(handle));
                continue;
            }

            if (!_windows.TryGetValue(handle, out var info) || info.Title != title)
            {
                info?.Forget();
                info = new WindowInfo(handle, title, now);
                _windows[handle] = info;
            }
            info.Refresh(now);
        }

        var meeting = MeetingWindow();
        MeetingSnapshot? meetingSnapshot = null;
        if (meeting is not null)
        {
            // Nome da reunião vem da janela grande; a compacta não tem.
            var titled = _windows.Values.Where(w => w.HasMeeting).Select(w => w.Title)
                .FirstOrDefault(t => TeamsText.MeetingTitle(t) is not null);
            meetingSnapshot = new MeetingSnapshot(titled ?? meeting.Title, meeting.NameOf(TeamsIds.Microphone),
                meeting.NameOf(TeamsIds.Camera), meeting.NameOf(TeamsIds.RaiseHand),
                _windows.Values.Where(w => w.HasMeeting).Any(w => w.HasReactions(now)));
        }
        return new TeamsSnapshot(true, meetingSnapshot, toasts);
    }

    /// <summary>A janela da reunião: a que não está minimizada, se houver duas (grande minimizada + compacta).</summary>
    private WindowInfo? MeetingWindow() => MeetingWindows().FirstOrDefault();

    private IEnumerable<WindowInfo> MeetingWindows() =>
        _windows.Values.Where(w => w.HasMeeting).OrderBy(w => Native.IsIconic(w.Handle) ? 1 : 0);

    public bool ClickMeeting(string automationId)
    {
        foreach (var window in MeetingWindows())
        {
            if (window.Find(automationId) is { } element && Click(window.Handle, element))
                return true;
        }
        return false;
    }

    public bool WaitAndClickMeeting(string automationId, TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        do
        {
            if (ClickMeeting(automationId))
                return true;
            Thread.Sleep(120);
        }
        while (watch.Elapsed < timeout);
        return false;
    }

    public bool MeetingHas(string automationId) => MeetingWindows().Any(w => w.Find(automationId) is not null);

    public bool ClickToastButton(nint toast, IReadOnlyList<Regex> names)
    {
        if (!Native.IsWindow(toast))
            return false;
        try
        {
            var root = AutomationElement.FromHandle(toast);
            var buttons = root.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)).Cast<AutomationElement>().ToList();
            foreach (var pattern in names)
            {
                foreach (var button in buttons)
                {
                    string name;
                    try
                    {
                        name = button.Current.Name;
                    }
                    catch (ElementNotAvailableException)
                    {
                        continue;
                    }
                    if (pattern.IsMatch(name))
                        return Click(toast, button);
                }
            }
        }
        catch (ElementNotAvailableException)
        {
        }
        return false;
    }

    private ToastSnapshot ReadToast(nint handle)
    {
        if (_toasts.TryGetValue(handle, out var known))
            return known;
        var items = new List<UiItem>();
        try
        {
            Native.Nudge(handle);
            var root = AutomationElement.FromHandle(handle);
            var condition = new OrCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
            foreach (AutomationElement element in root.FindAll(TreeScope.Descendants, condition))
            {
                try
                {
                    var current = element.Current;
                    var kind = current.ControlType == ControlType.Button ? UiKind.Button : UiKind.Text;
                    items.Add(new UiItem(kind, current.AutomationId ?? "", current.Name ?? ""));
                }
                catch (ElementNotAvailableException)
                {
                }
            }
        }
        catch (ElementNotAvailableException)
        {
        }
        var snapshot = new ToastSnapshot(handle, items);
        // Guarda só depois que a árvore montou: até lá, lê de novo a cada volta.
        if (TeamsText.Parse(items) != ToastContent.Pending)
            _toasts[handle] = snapshot;
        return snapshot;
    }

    /// <summary>
    /// Clique postado no centro do elemento, na janela do Chromium; se não der (janela sem a filha do Chromium,
    /// ponto fora), aperta pelo InvokePattern, que funciona mas pode trazer o Teams para frente.
    /// </summary>
    private static bool Click(nint top, AutomationElement element)
    {
        try
        {
            var rect = element.Current.BoundingRectangle;
            var render = Native.RenderWidget(top);
            if (render != 0 && !rect.IsEmpty && rect.Width > 0 &&
                Native.PostClick(render, (int)(rect.X + rect.Width / 2), (int)(rect.Y + rect.Height / 2)))
                return true;
            if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var pattern))
            {
                ((InvokePattern)pattern).Invoke();
                return true;
            }
        }
        catch (ElementNotAvailableException)
        {
        }
        catch (InvalidOperationException)
        {
        }
        return false;
    }

    private static HashSet<uint> TeamsPids()
    {
        var pids = new HashSet<uint>();
        foreach (var process in Process.GetProcessesByName(ProcessName))
        {
            using (process)
                pids.Add((uint)process.Id);
        }
        return pids;
    }

    private static HashSet<nint> TopWindows(HashSet<uint> pids)
    {
        var tops = new HashSet<nint>();
        Native.EnumWindows((h, _) =>
        {
            Native.GetWindowThreadProcessId(h, out var pid);
            if (pids.Contains(pid) && Native.IsWindowVisible(h))
                tops.Add(h);
            return true;
        }, 0);
        return tops;
    }

    public void Dispose()
    {
        _windows.Clear();
        _toasts.Clear();
    }

    /// <summary>Uma janela grande do Teams (principal, reunião, compacta) e os botões da reunião achados nela.</summary>
    private sealed class WindowInfo(nint handle, string title, DateTime since)
    {
        private readonly Dictionary<string, AutomationElement> _elements = [];
        private DateTime _checkedAt = DateTime.MinValue;

        public nint Handle { get; } = handle;
        public string Title { get; } = title;
        public bool HasMeeting { get; private set; }

        private bool _hasReactions = true;
        private DateTime _reactionsCheckedAt = DateTime.MinValue;

        public void Forget()
        {
            _elements.Clear();
            HasMeeting = false;
            _hasReactions = true;
            _reactionsCheckedAt = DateTime.MinValue;
        }

        /// <summary>
        /// A chamada tem o botão Reagir. Achado fica guardado; ausente, procura de novo a cada poucos segundos (a
        /// busca na árvore toda sai cara para repetir a cada leitura).
        /// </summary>
        public bool HasReactions(DateTime now)
        {
            if (_elements.ContainsKey(TeamsIds.ReactionMenu) && Find(TeamsIds.ReactionMenu) is not null)
                return true;
            if (now - _reactionsCheckedAt < TimeSpan.FromSeconds(5))
                return _hasReactions;
            _reactionsCheckedAt = now;
            _hasReactions = Find(TeamsIds.ReactionMenu) is not null || Find(TeamsIds.RaiseHand) is not null;
            return _hasReactions;
        }

        /// <summary>Confere se a reunião continua (ou apareceu) nesta janela.</summary>
        public void Refresh(DateTime now)
        {
            if (HasMeeting)
            {
                // Botão de sair sumiu = acabou a reunião nesta janela.
                if (NameOf(TeamsIds.HangUp) is null)
                    Forget();
                return;
            }
            var interval = now - since < YoungWindow ? YoungRecheck : OldRecheck;
            if (now - _checkedAt < interval)
                return;
            _checkedAt = now;
            Native.Nudge(Handle);
            HasMeeting = Find(TeamsIds.HangUp) is not null && Find(TeamsIds.Microphone) is not null;
            // A mão fica na barra só na janela compacta; na grande, dentro do menu (e aí não acha).
            if (HasMeeting)
                Find(TeamsIds.RaiseHand);
        }

        /// <summary>Nome atual do botão; <c>null</c> se ele não está (mais) na janela.</summary>
        public string? NameOf(string automationId)
        {
            if (_elements.TryGetValue(automationId, out var element))
            {
                try
                {
                    return element.Current.Name;
                }
                catch (ElementNotAvailableException)
                {
                    _elements.Remove(automationId);
                }
            }
            // A mão só fica na barra da janela compacta; nos outros casos procurar a cada volta sai caro.
            if (automationId == TeamsIds.RaiseHand)
                return null;
            return Find(automationId) is { } found ? SafeName(found) : null;
        }

        public AutomationElement? Find(string automationId)
        {
            if (_elements.TryGetValue(automationId, out var cached))
            {
                try
                {
                    _ = cached.Current.Name;
                    if (!cached.Current.IsOffscreen || IsCore(automationId))
                        return cached;
                }
                catch (ElementNotAvailableException)
                {
                }
                _elements.Remove(automationId);
            }
            try
            {
                var root = AutomationElement.FromHandle(Handle);
                var found = root.FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.AutomationIdProperty, automationId));
                // Escondido (menu fechado) conta como ausente.
                if (found is null || (found.Current.IsOffscreen && !IsCore(automationId)))
                    return null;
                // Itens de menu (reações) não ficam guardados: o menu fecha e o elemento morre.
                if (IsToolbarButton(automationId))
                    _elements[automationId] = found;
                return found;
            }
            catch (ElementNotAvailableException)
            {
                return null;
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        }

        private static bool IsToolbarButton(string id) =>
            id is TeamsIds.Microphone or TeamsIds.Camera or TeamsIds.HangUp or TeamsIds.ReactionMenu or TeamsIds.RaiseHand;

        /// <summary>Botões que valem mesmo com a janela minimizada (o Teams marca tudo como fora da tela).</summary>
        private static bool IsCore(string id) => id is TeamsIds.HangUp or TeamsIds.Microphone or TeamsIds.Camera;

        private static string? SafeName(AutomationElement element)
        {
            try
            {
                return element.Current.Name;
            }
            catch (ElementNotAvailableException)
            {
                return null;
            }
        }
    }

    private static class Native
    {
        public delegate bool EnumProc(nint hwnd, nint lParam);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumProc callback, nint lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(nint parent, EnumProc callback, nint lParam);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(nint hwnd);

        [DllImport("user32.dll")]
        public static extern bool IsWindow(nint hwnd);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(nint hwnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassNameW(nint hwnd, StringBuilder buffer, int size);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowTextW(nint hwnd, StringBuilder buffer, int size);

        [DllImport("user32.dll")]
        private static extern nint SendMessageTimeout(nint hwnd, uint msg, nint wParam, nint lParam, uint flags, uint timeout, out nint result);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(nint hwnd, uint msg, nint wParam, nint lParam);

        [DllImport("user32.dll")]
        private static extern bool ScreenToClient(nint hwnd, ref Point point);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(nint hwnd, out Rect rect);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(nint hwnd, out Rect rect);

        [StructLayout(LayoutKind.Sequential)]
        private struct Point
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left, Top, Right, Bottom;
        }

        private const uint WmGetObject = 0x003D;
        private const uint WmMouseMove = 0x0200;
        private const uint WmLButtonDown = 0x0201;
        private const uint WmLButtonUp = 0x0202;
        private const uint SmtoAbortIfHung = 0x0002;
        private const int ObjIdClient = -4;

        public static string TitleOf(nint hwnd)
        {
            var buffer = new StringBuilder(512);
            GetWindowTextW(hwnd, buffer, buffer.Capacity);
            return buffer.ToString();
        }

        private static string ClassOf(nint hwnd)
        {
            var buffer = new StringBuilder(256);
            GetClassNameW(hwnd, buffer, buffer.Capacity);
            return buffer.ToString();
        }

        public static (int Width, int Height) SizeOf(nint hwnd) =>
            GetWindowRect(hwnd, out var r) ? (r.Right - r.Left, r.Bottom - r.Top) : (0, 0);

        /// <summary>Pede a árvore de acessibilidade à janela e às filhas: o Chromium só monta quando alguém pede.</summary>
        public static void Nudge(nint top)
        {
            var all = new List<nint> { top };
            EnumChildWindows(top, (h, _) =>
            {
                all.Add(h);
                return true;
            }, 0);
            foreach (var h in all)
                SendMessageTimeout(h, WmGetObject, 0, ObjIdClient, SmtoAbortIfHung, 250, out _);
        }

        public static nint RenderWidget(nint top)
        {
            nint found = 0;
            EnumChildWindows(top, (h, _) =>
            {
                if (ClassOf(h) != "Chrome_RenderWidgetHostHWND")
                    return true;
                found = h;
                return false;
            }, 0);
            return found;
        }

        /// <summary>Mouse para, aperta e solta no ponto (coordenadas de tela), direto na fila da janela.</summary>
        public static bool PostClick(nint window, int screenX, int screenY)
        {
            var point = new Point { X = screenX, Y = screenY };
            if (!ScreenToClient(window, ref point) || !GetClientRect(window, out var client))
                return false;
            if (point.X < 0 || point.Y < 0 || point.X >= client.Right - client.Left || point.Y >= client.Bottom - client.Top)
                return false;
            var lParam = (nint)((point.Y << 16) | (point.X & 0xFFFF));
            return PostMessage(window, WmMouseMove, 0, lParam)
                   && PostMessage(window, WmLButtonDown, 1, lParam)
                   && PostMessage(window, WmLButtonUp, 0, lParam);
        }
    }
}
