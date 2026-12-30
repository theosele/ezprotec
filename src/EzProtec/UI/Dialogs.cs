using EzProtec.Core;
using EzProtec.Security;

namespace EzProtec.UI;

/// <summary>Diálogos próprios, porque o MessageBox do Windows apareceria nas capturas.</summary>
internal static class Dialogs
{
    private sealed class DialogForm : GuardedForm
    {
        private readonly FlowLayoutPanel _body = new()
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
            AutoSize = true, Padding = new Padding(20, 18, 20, 6),
        };
        private readonly FlowLayoutPanel _buttons = new()
        {
            Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Padding = new Padding(16, 8, 16, 14),
        };

        public DialogForm(string title, IWin32Window? owner)
        {
            Text = title;
            BackColor = Theme.Surface;
            ForeColor = Theme.Text;
            Font = new Font("Segoe UI", 10);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = owner is null;
            StartPosition = owner is null ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Controls.Add(_body);
            Controls.Add(_buttons);
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.Frame(this); }

        public T Put<T>(T control) where T : Control { _body.Controls.Add(control); return control; }

        public void Label(string text) =>
            Put(new Label { Text = text, AutoSize = true, MaximumSize = new Size(360, 0), Margin = new Padding(3, 3, 3, 8) });

        /// <summary>Confere os campos ao confirmar; com erro, mostra o motivo e mantém a janela aberta.</summary>
        public void Validate(Func<string?> check)
        {
            var error = Put(new Label { AutoSize = true, MaximumSize = new Size(360, 0), ForeColor = Theme.Danger, Margin = new Padding(3, 0, 3, 4) });
            FormClosing += (_, e) =>
            {
                if (DialogResult != DialogResult.OK) return;
                UseWaitCursor = true;
                error.Text = check() ?? "";
                UseWaitCursor = false;
                e.Cancel = error.Text != "";
            };
        }

        // Acrescentados da direita para a esquerda.
        public void Button(string text, DialogResult result)
        {
            var button = new PillButton
            {
                Text = text, DialogResult = result, AutoSize = true, MinimumSize = new Size(92, 36), Primary = result == DialogResult.OK, Margin = new Padding(6, 3, 0, 3),
            };
            _buttons.Controls.Add(button);
            if (result == DialogResult.Cancel) CancelButton = button;
            else if (result == DialogResult.OK) AcceptButton = button;
        }
    }

    private static TextBox Field(TextBox box)
    {
        box.BorderStyle = BorderStyle.FixedSingle;
        box.BackColor = Theme.Field;
        box.ForeColor = Theme.Text;
        return box;
    }

    public static void Notice(IWin32Window? owner, string text)
    {
        using var form = new DialogForm("EzProtec", owner);
        form.Label(text);
        form.Button("OK", DialogResult.OK);
        form.ShowDialog(owner);
    }

    private static bool _showingError;

    /// <summary>Erro inesperado na interface. Um aviso por vez, para não empilhar janelas.</summary>
    public static void Error(Exception e)
    {
        if (_showingError) return;
        _showingError = true;
        try
        {
            Notice(Form.ActiveForm, e is IOException or UnauthorizedAccessException
                ? "Não foi possível gravar seus dados, então a última ação pode não ter sido salva.\n\n" +
                  "Confira se há espaço em disco e se a pasta de dados do EzProtec ainda existe.\n\nDetalhe: " + e.Message
                : "Ocorreu um erro inesperado. Se ele se repetir, feche e abra o EzProtec.\n\nDetalhe: " + e.Message);
        }
        finally { _showingError = false; }
    }

    public static bool Confirm(IWin32Window? owner, string text, string yes)
    {
        using var form = new DialogForm("EzProtec", owner);
        form.Label(text);
        form.Button("Cancelar", DialogResult.Cancel);
        form.Button(yes, DialogResult.OK);
        return form.ShowDialog(owner) == DialogResult.OK;
    }

    public static string? Prompt(IWin32Window? owner, string title, string label, string value)
    {
        using var form = new DialogForm(title, owner);
        form.Label(label);
        var box = form.Put(Field(new TextBox { Text = value, Width = 320, MaxLength = 40 }));
        form.Button("Cancelar", DialogResult.Cancel);
        form.Button("OK", DialogResult.OK);
        form.Shown += (_, _) => { box.Focus(); box.SelectAll(); };
        return form.ShowDialog(owner) == DialogResult.OK && box.Text.Trim() != "" ? box.Text.Trim() : null;
    }

    /// <summary>Seed, tipo e dificuldade do mundo novo; null se cancelado. Texto que não é número também serve de seed.</summary>
    public static (uint Seed, Core.Rts.WorldKind Kind, Core.Rts.Difficulty Level, Core.Rts.Ending End)? NewVillage(IWin32Window? owner, string text)
    {
        using var form = new DialogForm("Nova vila", owner);
        form.Label(text + "Seed (vazia: sorteia)");
        var box = form.Put(Field(new TextBox { Width = 320, MaxLength = 40, AccessibleName = "Seed do mundo" }));
        // Cada grupo em um painel próprio, para as escolhas de um não desmarcarem as do outro.
        RadioButton[] Choices(string title, int chosen, params string[] names)
        {
            form.Label(title);
            var group = form.Put(new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(3, 0, 3, 8) });
            RadioButton[] made = [.. names.Select((name, i) => new RadioButton { Text = name, AutoSize = true, Checked = i == chosen, ForeColor = Theme.Text, Margin = new Padding(3, 0, 10, 0) })];
            group.Controls.AddRange(made);
            return made;
        }
        var kinds = Choices("Mundo", 0, "Terra firme", "Oceanos e ilhas");
        var levels = Choices("Dificuldade", (int)Core.Rts.Difficulty.Normal, Core.Rts.Rules.Levels);
        var endings = Choices("Com amigos", 0, "Livre", "Um só deus");
        form.Button("Cancelar", DialogResult.Cancel);
        form.Button("Criar vila", DialogResult.OK);
        form.Shown += (_, _) => box.Focus();
        return form.ShowDialog(owner) == DialogResult.OK ? (SeedFrom(box.Text), (Core.Rts.WorldKind)Array.FindIndex(kinds, k => k.Checked), (Core.Rts.Difficulty)Array.FindIndex(levels, l => l.Checked), (Core.Rts.Ending)Array.FindIndex(endings, e => e.Checked)) : null;
    }

    internal static uint SeedFrom(string text)
    {
        text = text.Trim();
        if (text == "") return (uint)Random.Shared.NextInt64(uint.MaxValue);
        if (uint.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var seed)) return seed;
        var hash = 2166136261u; // sempre o mesmo resultado em qualquer computador, ao contrário de GetHashCode
        foreach (var c in text.ToLowerInvariant()) hash = unchecked((hash ^ c) * 16777619);
        return hash;
    }

    /// <summary>Repositório das atualizações; null se cancelado.</summary>
    public static string? UpdateSource(IWin32Window owner, string current)
    {
        using var form = new DialogForm("Origem das atualizações", owner);
        form.Label("Repositório do GitHub (dono/repositório). Deixe vazio para usar o padrão.");
        var box = form.Put(new TextBox { Text = current, Width = 280, MaxLength = 200, AccessibleName = "Repositório do GitHub" });
        form.Label("As versões novas são instaladas sozinhas: use só um repositório em que você confia.");
        form.Validate(() => GitHubRelease.ParseSource(box.Text) is null ? "Use o formato dono/repositório." : null);
        form.Button("Cancelar", DialogResult.Cancel);
        form.Button("Salvar", DialogResult.OK);
        form.Shown += (_, _) => { box.Focus(); box.SelectAll(); };
        return form.ShowDialog(owner) == DialogResult.OK ? GitHubRelease.ParseSource(box.Text) : null;
    }

    /// <summary>Duas etapas, escolher e repetir; <paramref name="save"/> recebe o PIN quando os dois são iguais.</summary>
    private static PinForm.Step[] ChooseSteps(int first, string text, Func<string, string?> save)
    {
        var chosen = "";
        return
        [
            new(first == 0 ? "Crie seu PIN" : "Novo PIN", text, pin => { chosen = pin; return null; }, first),
            new("Repita o PIN", "Digite o mesmo PIN mais uma vez.", pin => pin == chosen ? save(pin) : "Os PINs não são iguais. Escolha de novo.", first),
        ];
    }

    public static string? NewPin(string text)
    {
        string? result = null;
        using var form = new PinForm("EzProtec", null, ChooseSteps(0, text, pin => { result = pin; return null; }));
        return form.ShowDialog() == DialogResult.OK ? result : null;
    }

    /// <returns>OK se abriu; Retry para redefinir o PIN; Cancel se desistiu.</returns>
    public static DialogResult AskPin(Func<string, bool> open, WaitHandle? minimizedUntil = null)
    {
        var failures = 0;
        long blockedUntil = 0;
        using var form = new PinForm("EzProtec", null, [new("Bem-vindo de volta", "Digite seu PIN para entrar.", pin =>
        {
            var wait = blockedUntil - Environment.TickCount64;
            if (wait > 0) return $"Muitas tentativas. Aguarde {wait / 1000 + 1} s.";
            if (open(pin)) return null;
            if (++failures >= 5) blockedUntil = Environment.TickCount64 + 30_000;
            return "PIN incorreto.";
        }, 0)], "Esqueci o PIN");
        if (minimizedUntil is not null) form.StartMinimized(minimizedUntil);
        return form.ShowDialog();
    }

    public static bool ChangePin(IWin32Window owner, ChatStore store)
    {
        var current = "";
        using var form = new PinForm("Alterar PIN", owner,
        [
            new("PIN atual", "Digite o PIN que você usa hoje.", pin =>
            {
                if (!store.IsPin(pin)) return "PIN incorreto.";
                current = pin;
                return null;
            }, 0),
            .. ChooseSteps(1, "Escolha de 4 a 8 números.", pin => { store.ChangePin(current, pin); return null; }),
        ]);
        return form.ShowDialog(owner) == DialogResult.OK;
    }

    /// <summary>Nome e participantes de um grupo; null se cancelado.</summary>
    public static (string Name, string[] People)? EditGroup(IWin32Window owner, ChatStore store, ChatNode node, Group? group)
    {
        using var form = new DialogForm(group is null ? "Novo grupo" : "Editar grupo", owner);
        form.Label("Nome do grupo:");
        var name = form.Put(Field(new TextBox { Width = 320, MaxLength = 40, Text = group?.Name ?? "", AccessibleName = "Nome do grupo" }));
        form.Label("Participantes:");
        var people = store.Contacts.Where(c => c.Added || node.IsOnline(c.Id)).Select(c => c.Id)
            .Union(group?.Members.Select(m => m.Id) ?? []).Where(id => id != store.Identity.Id)
            .Select(id => (Id: id, Name: store.NameOf(id, group))).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        var list = form.Put(new CheckedListBox
        {
            Width = 320, Height = 220, CheckOnClick = true, IntegralHeight = false, BorderStyle = BorderStyle.None, BackColor = Theme.Field, ForeColor = Theme.Text,
        });
        foreach (var person in people) list.Items.Add(person.Name, group?.Has(person.Id) == true);
        form.Validate(() => ChatStore.CleanName(name.Text) == "" ? "Dê um nome ao grupo."
            : list.CheckedIndices.Count == 0 ? "Escolha pelo menos uma pessoa."
            : list.CheckedIndices.Count >= ChatStore.MaxMembers ? $"Um grupo pode ter até {ChatStore.MaxMembers} pessoas." : null);
        form.Button("Cancelar", DialogResult.Cancel);
        form.Button(group is null ? "Criar" : "Salvar", DialogResult.OK);
        form.Shown += (_, _) => name.Focus();
        return form.ShowDialog(owner) == DialogResult.OK
            ? (name.Text, [.. list.CheckedIndices.Cast<int>().Select(i => people[i].Id)]) : null;
    }

    /// <summary>Quem convidar para o jogo; null se cancelado.</summary>
    public static string[]? PickFriends(IWin32Window owner, (string Id, string Name)[] people, int most)
    {
        using var form = new DialogForm("Convidar amigos", owner);
        form.Label("Quem está on-line:");
        var list = form.Put(new CheckedListBox
        {
            Width = 320, Height = 220, CheckOnClick = true, IntegralHeight = false, BorderStyle = BorderStyle.None, BackColor = Theme.Field, ForeColor = Theme.Text, AccessibleName = "Quem convidar",
        });
        foreach (var person in people) list.Items.Add(person.Name);
        form.Validate(() => list.CheckedIndices.Count == 0 ? "Escolha pelo menos uma pessoa." : list.CheckedIndices.Count > most ? $"Cabem mais {most} neste mundo." : null);
        form.Button("Cancelar", DialogResult.Cancel);
        form.Button("Convidar", DialogResult.OK);
        form.Shown += (_, _) => list.Focus();
        return form.ShowDialog(owner) == DialogResult.OK ? [.. list.CheckedIndices.Cast<int>().Select(i => people[i].Id)] : null;
    }

    /// <summary>Mostra o código de segurança. Retorna true se a verificação mudou.</summary>
    public static bool Verify(IWin32Window owner, ChatStore store, Contact contact)
    {
        using var form = new DialogForm("Código de segurança", owner);
        form.Label($"Compare este código com o que aparece para {contact.Name}, pessoalmente ou por telefone. " +
            "Se forem iguais, ninguém está interceptando a conversa.");
        var groups = Identity.SafetyCode(store.Identity.Id, contact.Id).Split(' ');
        form.Put(new Label
        {
            Text = string.Join("\n", groups.Chunk(4).Select(row => string.Join("  ", row))),
            Font = new Font("Consolas", 14), AutoSize = true,
            BackColor = Theme.Field, ForeColor = Theme.Text, Padding = new Padding(16, 12, 16, 12), Margin = new Padding(3, 3, 3, 8),
        });
        form.Label(contact.Verified ? "Situação: verificado." : "Situação: ainda não verificado.");
        form.Button("Fechar", DialogResult.Cancel);
        form.Button(contact.Verified ? "Desfazer verificação" : "Os códigos são iguais", DialogResult.OK);
        if (form.ShowDialog(owner) != DialogResult.OK) return false;
        store.SetVerified(contact.Id, !contact.Verified);
        return true;
    }
}
