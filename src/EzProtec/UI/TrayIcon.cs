using System.ComponentModel;
using System.Runtime.InteropServices;

namespace EzProtec.UI;

/// <summary>Ícone perto do relógio. No lugar do NotifyIcon do WinForms, que não deixa escolher o ícone da notificação.</summary>
internal sealed unsafe class TrayIcon : NativeWindow, IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Data
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, Callback;
        public nint Icon;
        public fixed char Tip[128];
        public uint State, StateMask;
        public fixed char Info[256];
        public uint Version;
        public fixed char InfoTitle[64];
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    [DllImport("shell32.dll")] private static extern int Shell_NotifyIconW(uint action, Data* data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessageW(string name);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);

    private const uint Add = 0, Modify = 1, Delete = 2, HasMessage = 1, HasIcon = 2, HasTip = 4, HasInfo = 0x10;
    private const int Callback = 0x8001;
    private static readonly uint TaskbarCreated = RegisterWindowMessageW("TaskbarCreated");

    private readonly string _tip;
    private Icon? _icon;
    private nint _balloon;
    private bool _added;

    public ContextMenuStrip? Menu;
    public event Action? Click;
    public event Action? NotificationClick;

    public TrayIcon(string tip)
    {
        _tip = tip;
        CreateHandle(new CreateParams());
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Icon? Icon
    {
        get => _icon;
        set
        {
            if (_icon == value) return;
            _icon = value;
            Place();
        }
    }

    private Data New() => new() { Size = (uint)sizeof(Data), Window = Handle, Id = 1 };

    private static void Write(char* to, int room, string text) => text.AsSpan(0, Math.Min(text.Length, room - 1)).CopyTo(new Span<char>(to, room));

    private void Place()
    {
        if (_icon is null || Handle == 0) return;
        var data = New();
        (data.Flags, data.Callback, data.Icon) = (HasMessage | HasIcon | HasTip, Callback, _icon.Handle);
        Write(data.Tip, 128, _tip);
        // Se a barra de tarefas ainda não estiver pronta, ela avisa quando estiver.
        if (!_added || Shell_NotifyIconW(Modify, &data) == 0) _added = Shell_NotifyIconW(Add, &data) != 0;
    }

    public void Remove()
    {
        if (!_added) return;
        var data = New();
        Shell_NotifyIconW(Delete, &data);
        _added = false;
    }

    /// <returns>False se o Windows recusou.</returns>
    public bool Notify(string title, string text, Bitmap picture)
    {
        if (!_added) return false;
        var size = SystemInformation.IconSize;
        using var small = new Bitmap(size.Width, size.Height);
        using (var g = Graphics.FromImage(small))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.DrawImage(picture, 0, 0, size.Width, size.Height);
        }
        var old = _balloon;
        _balloon = small.GetHicon();
        var data = New();
        (data.Flags, data.InfoFlags, data.BalloonIcon) = (HasInfo, 0x24, _balloon); // ícone próprio, no tamanho grande
        Write(data.Info, 256, text);
        Write(data.InfoTitle, 64, title);
        var shown = Shell_NotifyIconW(Modify, &data) != 0;
        if (old != 0) DestroyIcon(old);
        return shown;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Callback)
        {
            switch ((int)m.LParam & 0xFFFF)
            {
                case 0x202: Click?.Invoke(); break; // botão esquerdo
                case 0x205: // botão direito
                    SetForegroundWindow(Handle); // sem isto, o menu não fecha ao clicar fora
                    Menu?.Show(Cursor.Position);
                    break;
                case 0x405: NotificationClick?.Invoke(); break;
            }
            return;
        }
        if (m.Msg == TaskbarCreated) { _added = false; Place(); } // o Explorer reiniciou
        if (m.Msg == 0x10) return; // o WM_CLOSE do atualizador é para a janela principal
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        Remove();
        if (_balloon != 0) DestroyIcon(_balloon);
        _balloon = 0;
        DestroyHandle();
    }
}
