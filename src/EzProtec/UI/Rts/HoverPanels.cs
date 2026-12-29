using EzProtec.Core.Rts;

namespace EzProtec.UI.Rts;

/// <summary>Quadro pequeno por cima do mapa, com um título e linhas de "nome: valor". O mouse passa por ele como se não estivesse ali.</summary>
internal abstract class HoverPanel : VillageControl
{
    protected readonly record struct Row(string Name, string Value, bool Quiet = false);

    private string _title = "";
    private List<Row> _rows = [];

    protected void Fill(string title, List<Row> rows, int width)
    {
        (_title, _rows) = (title, rows);
        var hash = new HashCode();
        hash.Add(title);
        foreach (var row in rows) hash.Add(row);
        Size = new Size(S(width), S(38) + rows.Count * S(20));
        ShowIfChanged(hash.ToHashCode());
    }

    protected override void Draw(Graphics g)
    {
        g.Clear(Back);
        using (var pen = new Pen(Line)) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        Theme.Write(g, _title, Theme.Font(S(14), true), new Rectangle(S(10), S(6), Width - S(20), S(22)), Gold);
        for (var i = 0; i < _rows.Count; i++)
        {
            var r = new Rectangle(S(10), S(30) + i * S(20), Width - S(20), S(20));
            var font = Theme.Font(S(13));
            var value = Theme.Width(g, _rows[i].Value, font) + S(4);
            Theme.Write(g, _rows[i].Name, font, r with { Width = r.Width - value }, _rows[i].Quiet ? Dim : Bright);
            Theme.Write(g, _rows[i].Value, font, r with { X = r.Right - value, Width = value }, _rows[i].Quiet ? Dim : Bright, TextFormatFlags.Right);
        }
    }

    protected override void WndProc(ref Message m)
    {
        const int hitTest = 0x84, transparent = -1;
        if (m.Msg == hitTest) m.Result = transparent; else base.WndProc(ref m);
    }
}

/// <summary>Ao lado do ponteiro, com o solo à mostra: o que dá para fazer naquele chão e a que velocidade se anda nele.</summary>
internal sealed class SoilTip : HoverPanel
{
    public void Show(World world, int x, int y)
    {
        var ground = world.GroundAt(x, y);
        var bridge = world.BridgeAt(x, y) == 2;
        int speed = world.WalkSpeedAt(x, y), fertility = Rules.Fertility(ground);
        List<Row> rows =
        [
            new("Plantar", fertility > 0 ? $"{fertility}% da velocidade" : "não dá"),
            new("Andar a pé", speed == 0 ? "Impossível" : Times(speed)),
        ];
        if (speed > 0) rows.Add(new("A cavalo", Times(speed * 2)));
        if (ground == Ground.Rock) rows.Add(new("Mina", $"{world.MetalAt(x, y)}% metal, {100 - world.MetalAt(x, y)}% pedra"));
        var above = world.NodeAt(x, y) switch
        {
            NodeKind.Tree => "árvore", NodeKind.Berry => "frutas silvestres", NodeKind.Fruit => "árvore frutífera", NodeKind.Stone => "pedra", NodeKind.Metal => "metal", NodeKind.Fish => "cardume", NodeKind.Ruin => "ruína", _ => "",
        };
        if (bridge) rows.Add(new("Aqui há", "ponte", true));
        else if (above != "") rows.Add(new("Aqui há", $"{above} ({world.AmountAt(x, y)})", true));
        Fill(Rules.GroundNames[(int)ground], rows, 262);

        static string Times(int percent) => percent % 100 == 0 ? $"{percent / 100}x" : $"{percent / 100.0:0.0#}x".Replace('.', ',');
    }
}

/// <summary>Abre sob um recurso da barra de cima: quanto há de cada item daquela categoria, e onde.</summary>
internal sealed class ItemList : HoverPanel
{
    public void Show(Planet planet, World world, int me, int resource)
    {
        var player = world.Players[me];
        List<Row> rows = [];
        for (var i = Items.First(resource); i < Items.End(resource); i++)
            if (player.Stock[(Item)i] is > 0 and var amount) rows.Add(new(Items.Names[i], amount.ToString()));
        if (rows.Count == 0) rows.Add(new("Nada guardado", "", true));
        var carried = world.Units.Where(u => u.Owner == me && u.Amount > 0 && (int)u.Carrying == resource).Sum(u => u.Amount);
        if (carried > 0) rows.Add(new("Nas mãos dos aldeões", carried.ToString(), true));
        foreach (var (where, amount) in planet.Elsewhere(player.Key, world.RegionX, world.RegionY, resource)) rows.Add(new(where, amount.ToString(), true));
        Fill($"{Rules.ResourceNames[resource]}: {player.Stock[resource]}", rows, 250);
    }
}
