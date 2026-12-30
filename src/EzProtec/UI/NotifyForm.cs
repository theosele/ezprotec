using EzProtec.Core;

namespace EzProtec.UI;

/// <summary>Configurar notificações: ligar, textos e ícone. Só vale ao salvar.</summary>
internal sealed class NotifyForm : Dialogs.DialogForm
{
    private readonly CheckBox _on;
    private readonly TextBox _message, _invite;
    private readonly PictureBox _face;
    private readonly Bitmap _app;
    private Bitmap? _picture;

    public bool On => _on.Checked;
    public (string Message, string Invite) Texts => (Chosen(_message, ChatStore.DefaultNotifyMessage), Chosen(_invite, ChatStore.DefaultNotifyInvite));
    public bool PictureChanged { get; private set; }

    private static string Chosen(TextBox box, string standard) => box.Text.Trim() is var text && text == standard ? "" : text;

    /// <param name="picture">O ícone escolhido, que passa a ser desta janela; null para o do programa.</param>
    /// <param name="test">Mostra uma notificação com o que está na janela.</param>
    public NotifyForm(bool on, (string Message, string Invite) texts, Bitmap? picture, Bitmap app, Action<string, Bitmap> test) : base("Configurar notificações", null)
    {
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        (_picture, _app) = (picture, app);
        _on = Put(new CheckBox { Text = "Mostrar notificações do Windows", Checked = on, AutoSize = true, Margin = new Padding(3, 3, 3, 12) });
        var fields = Put(new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Margin = Padding.Empty, Enabled = on });
        TextBox Text(string label, string value, string standard)
        {
            fields.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(3, 0, 3, 4) });
            var box = Dialogs.Field(new TextBox { Text = value != "" ? value : standard, Width = 340, MaxLength = ChatStore.MaxNotifyText, AccessibleName = label, Margin = new Padding(3, 0, 3, 12) });
            fields.Controls.Add(box);
            return box;
        }
        _message = Text("Nova mensagem", texts.Message, ChatStore.DefaultNotifyMessage);
        _invite = Text("Convite para jogar", texts.Invite, ChatStore.DefaultNotifyInvite);

        fields.Controls.Add(new Label { Text = "Ícone", AutoSize = true, Margin = new Padding(3, 0, 3, 4) });
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        _face = new PictureBox { Size = new Size(40, 40), SizeMode = PictureBoxSizeMode.Zoom, Image = _picture ?? app, Margin = new Padding(3, 0, 8, 3) };
        row.Controls.Add(_face);
        void Button(string text, Action click)
        {
            var button = new PillButton { Text = text, AutoSize = true, MinimumSize = new Size(80, 36), Margin = new Padding(0, 2, 6, 3) };
            button.Click += (_, _) => click();
            row.Controls.Add(button);
        }
        Button("Escolher...", Choose);
        Button("Padrão", () => SetPicture(null));
        Button("Testar", () => test(_message.Text.Trim() is { Length: > 0 } text ? text : ChatStore.DefaultNotifyMessage, _picture ?? _app));
        fields.Controls.Add(row);
        _on.CheckedChanged += (_, _) => fields.Enabled = _on.Checked;

        this.Button("Cancelar", DialogResult.Cancel);
        this.Button("Salvar", DialogResult.OK);
    }

    private void SetPicture(Bitmap? picture)
    {
        _face.Image = picture ?? _app;
        _picture?.Dispose();
        _picture = picture;
        PictureChanged = true;
    }

    private void Choose()
    {
        using var dialog = new OpenFileDialog { Title = "EzProtec - Escolher ícone", Filter = "Imagens|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        using var picture = Pictures.LoadFile(dialog.FileName, new Size(256, 256), true);
        if (picture is null) Dialogs.Notice(this, "Não foi possível usar este arquivo. Escolha uma imagem JPG, PNG, BMP, GIF ou WebP de até 50 MB.");
        else SetPicture(Square(picture));
    }

    /// <summary>Centraliza em um quadrado transparente, para não esticar.</summary>
    private static Bitmap Square(Bitmap picture)
    {
        var side = Math.Max(picture.Width, picture.Height);
        var square = new Bitmap(side, side);
        using var g = Graphics.FromImage(square);
        g.DrawImage(picture, (side - picture.Width) / 2, (side - picture.Height) / 2, picture.Width, picture.Height);
        return square;
    }

    /// <returns>Null para o ícone do programa.</returns>
    public byte[]? PicturePng()
    {
        if (_picture is null) return null;
        using var data = new MemoryStream();
        _picture.Save(data, System.Drawing.Imaging.ImageFormat.Png);
        return data.ToArray();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _picture?.Dispose();
    }
}
