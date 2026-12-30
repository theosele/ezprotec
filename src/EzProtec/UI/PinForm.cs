using System.Drawing.Drawing2D;
using EzProtec.Core;
using EzProtec.Security;

namespace EzProtec.UI;

/// <summary>
/// Teclado numérico para criar, digitar ou trocar o PIN. Aceita o mouse e o teclado do computador.
/// Segue as cores do resto do programa.
/// Cada etapa pede um PIN; a última chama a ação, que devolve o motivo se ele não servir.
/// </summary>
internal sealed class PinForm : GuardedForm
{
    /// <param name="Check">Recebe o PIN digitado; null aceita e passa à próxima etapa.</param>
    /// <param name="BackTo">Etapa para onde voltar quando recusado.</param>
    internal sealed record Step(string Title, string Text, Func<string, string?> Check, int BackTo);

    private const int Side = 24, Key = 72, Gap = 10, Inner = Key * 3 + Gap * 2;

    private readonly Step[] _steps;
    private readonly Label _title = Line(14, 32, 14, FontStyle.Bold);
    private readonly Label _text = Line(42, 62, 9, FontStyle.Regular);
    private readonly DotsBox _dots = new() { Bounds = new Rectangle(Side, 104, Inner, 50) };
    private readonly Label _error = Line(158, 34, 9, FontStyle.Regular);
    private readonly Button _ok;
    private string _pin = "";
    private int _step;
    private WaitHandle? _restoreSignal;
    private RegisteredWaitHandle? _restoreWait;

    public PinForm(string title, IWin32Window? owner, Step[] steps, string? forgot = null)
    {
        _steps = steps;
        Text = title;
        BackColor = Theme.Surface;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        ShowInTaskbar = owner is null; // ao abrir o programa ainda não há ícone perto do relógio
        StartPosition = owner is null ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent;
        _error.ForeColor = Theme.Danger;
        _title.ForeColor = Theme.Text;
        _text.ForeColor = Theme.Muted;
        Controls.AddRange([_title, _text, _dots, _error]);

        const int top = 196;
        for (var i = 0; i < 12; i++)
        {
            var label = i switch { 9 => "⌫", 10 => "0", 11 => "OK", _ => (i + 1).ToString() };
            var button = new PillButton
            {
                Text = label, Bounds = new Rectangle(Side + i % 3 * (Key + Gap), top + i / 3 * (52 + Gap), Key, 52), TabStop = false,
                Key = i != 11, Primary = i == 11, Font = new Font("Segoe UI Semibold", 13),
            };
            if (i == 9) { button.AccessibleName = "Apagar"; button.Click += (_, _) => Erase(); }
            else if (i == 11) button.Click += (_, _) => Submit();
            else button.Click += (_, _) => Type(label[0]);
            Controls.Add(button);
        }
        _ok = Controls.OfType<PillButton>().Last();

        var bottom = top + 4 * (52 + Gap);
        if (forgot is not null)
        {
            var link = new LinkLabel
            {
                Text = forgot, Bounds = new Rectangle(Side, bottom + 2, Inner, 24), TextAlign = ContentAlignment.MiddleCenter,
                TabStop = false, LinkColor = Theme.Accent, ActiveLinkColor = Theme.Accent, LinkBehavior = LinkBehavior.HoverUnderline,
            };
            link.LinkClicked += (_, _) => DialogResult = DialogResult.Retry;
            Controls.Add(link);
            bottom += 30;
        }
        ClientSize = new Size(Inner + Side * 2, bottom + 10);
        GoTo(0, "");
    }

    private static Label Line(int top, int height, float size, FontStyle style) => new()
    {
        Bounds = new Rectangle(Side - 8, top, Inner + 16, height), TextAlign = ContentAlignment.MiddleCenter, Font = new Font(SystemFonts.MessageBoxFont!.FontFamily, size, style),
    };

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.Frame(this); }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (_restoreSignal is null) { Activate(); return; }
        _restoreWait = ThreadPool.RegisterWaitForSingleObject(_restoreSignal, (_, _) =>
        {
            try { BeginInvoke(() => { WindowState = FormWindowState.Normal; Activate(); }); }
            catch (InvalidOperationException) { /* fechando */ }
        }, null, Timeout.Infinite, false);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _restoreWait?.Unregister(null);
        base.OnFormClosed(e);
    }

    /// <summary>Abre só como botão na barra de tarefas, até o clique nele ou o sinal de que abriram o programa de novo.</summary>
    public void StartMinimized(WaitHandle restoreSignal)
    {
        _restoreSignal = restoreSignal;
        MinimizeBox = true;
        WindowState = FormWindowState.Minimized;
    }

    private void GoTo(int step, string error)
    {
        _step = step;
        _title.Text = _steps[step].Title;
        _text.Text = _steps[step].Text;
        _error.Text = error;
        SetPin("");
    }

    private void SetPin(string pin)
    {
        _pin = pin;
        _dots.Count = pin.Length;
        _dots.Invalidate();
        _ok.Enabled = pin.Length >= 4;
    }

    private void Type(char digit)
    {
        if (_pin.Length >= 8) return;
        _error.Text = "";
        SetPin(_pin + digit);
    }

    private void Erase() { if (_pin.Length > 0) SetPin(_pin[..^1]); }

    private void Submit()
    {
        if (!Vault.IsValidPin(_pin)) { _error.Text = "Use de 4 a 8 números."; return; }
        UseWaitCursor = true;
        _error.Text = "";
        Update(); // conferir o PIN é lento de propósito
        var error = _steps[_step].Check(_pin);
        UseWaitCursor = false;
        if (error is not null) GoTo(_steps[_step].BackTo, error);
        else if (_step + 1 < _steps.Length) GoTo(_step + 1, "");
        else DialogResult = DialogResult.OK;
    }

    // Aqui, e não em KeyDown, para valer mesmo com um botão em foco.
    protected override bool ProcessCmdKey(ref Message m, Keys key)
    {
        switch (key)
        {
            case >= Keys.D0 and <= Keys.D9: Type((char)('0' + (key - Keys.D0))); return true;
            case >= Keys.NumPad0 and <= Keys.NumPad9: Type((char)('0' + (key - Keys.NumPad0))); return true;
            case Keys.Back: Erase(); return true;
            case Keys.Enter: Submit(); return true;
            case Keys.Escape: DialogResult = DialogResult.Cancel; return true;
            default: return base.ProcessCmdKey(ref m, key);
        }
    }

    /// <summary>Uma bolinha por número digitado; o PIN em si nunca é desenhado.</summary>
    private sealed class DotsBox : Control
    {
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public int Count { get; set; }

        public DotsBox() => SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var scale = Width / (float)Inner;
            g.Clear(Theme.Surface);
            using var dot = new SolidBrush(Theme.Accent);
            using var ring = new Pen(Theme.Mix(Theme.Surface, Theme.Muted, 0.5), 1.5f * scale);
            // Quatro círculos vazios no começo; a partir do quinto número, um a mais por dígito.
            var shown = Math.Max(4, Count);
            float size = 14 * scale, step = 26 * scale, x = (Width - (shown - 1) * step - size) / 2;
            for (var i = 0; i < shown; i++)
            {
                if (i < Count) g.FillEllipse(dot, x + i * step, (Height - size) / 2, size, size);
                else g.DrawEllipse(ring, x + i * step, (Height - size) / 2, size, size);
            }
        }
    }
}
