using EzProtec.Core.Rts;

namespace EzProtec.UI.Rts;

/// <summary>Quadro pequeno por cima do mapa, com um título e linhas de "nome: valor". O mouse passa por ele como se não estivesse ali.</summary>
internal abstract class HoverPanel : VillageControl
{
    internal readonly record struct Row(string Name, string Value, bool Quiet = false, bool Title = false);

    private string _title = "", _beside = "";
    private List<Row> _rows = [];

    protected void Fill(string title, string beside, List<Row> rows, int width)
    {
        (_title, _beside, _rows) = (title, beside, rows);
        var hash = new HashCode();
        hash.Add(title);
        hash.Add(beside);
        foreach (var row in rows) hash.Add(row);
        Size = new Size(S(width), S(38) + rows.Count * S(20) + rows.Count(r => r.Title) * S(12));
        ShowIfChanged(hash.ToHashCode());
    }

    protected override void Draw(Graphics g)
    {
        g.Clear(Back);
        using (var pen = new Pen(Line)) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        Theme.Write(g, _title, Theme.Font(S(14), true), new Rectangle(S(10), S(6), Width - S(20), S(22)), Gold);
        if (_beside != "") Theme.Write(g, _beside, Theme.Font(S(13)), new Rectangle(S(10), S(6), Width - S(20), S(22)), Dim, TextFormatFlags.Right);
        var y = S(30);
        foreach (var row in _rows)
        {
            if (row.Title)
            {
                y += S(12);
                using var pen = new Pen(Line);
                g.DrawLine(pen, S(10), y - S(5), Width - S(10), y - S(5));
            }
            var r = new Rectangle(S(10), y, Width - S(20), S(20));
            var font = Theme.Font(S(row.Title ? 14 : 13), row.Title);
            var value = row.Value == "" ? 0 : Theme.Width(g, row.Value, Theme.Font(S(13))) + S(4);
            Theme.Write(g, row.Name, font, r with { Width = r.Width - value }, row.Title ? Gold : row.Quiet ? Dim : Bright);
            if (value > 0) Theme.Write(g, row.Value, Theme.Font(S(13)), r with { X = r.Right - value, Width = value }, row.Quiet || row.Title ? Dim : Bright, TextFormatFlags.Right);
            y += S(20);
        }
    }

    protected override void WndProc(ref Message m)
    {
        const int hitTest = 0x84, transparent = -1;
        if (m.Msg == hitTest) m.Result = transparent; else base.WndProc(ref m);
    }
}

/// <summary>Ao lado do ponteiro: quem está ali, o que há no chão e, por fim, o solo. Um embaixo do outro.</summary>
internal sealed class SoilTip : HoverPanel
{
    /// <param name="beings">Linhas de quem está ali, cada um começando por um título.</param>
    public void Show(World world, int x, int y, List<Row> beings, Building? building)
    {
        List<Row> rows = [.. beings];
        void Title(string name, string value = "") => rows.Add(new(name, value, Title: true));

        if (building is not null) Title(building.Spec.Name, building.Done ? world.InsideOf(building).Count is > 0 and var inside ? $"{inside} dentro" : "" : "em obra");
        if (world.CropAt(x, y) is >= 0 and var crop) Title("Plantação", crop switch { 0 => "semeada", 3 => "madura", _ => "crescendo" });
        var amount = world.AmountAt(x, y);
        if (world.NodeAt(x, y) is not NodeKind.None and var node)
        {
            Title(node switch { NodeKind.Tree => "Árvore", NodeKind.Berry => "Frutas silvestres", NodeKind.Fruit => "Árvore frutífera", NodeKind.Stone => "Pedras", NodeKind.Metal => "Minério", NodeKind.Fish => "Cardume", _ => "Ruína" });
            rows.Add(new(node == NodeKind.Ruin ? "Recursos" : Rules.ResourceNames[(int)Rules.Yields(node)], amount.ToString()));
            if (world.CutAt(x, y) is > 0 and var cut) rows.Add(new("Derrubada", $"{cut}%"));
        }
        else if (world.IsBareFruitTree(x, y)) Title("Árvore frutífera", "sem frutas");
        else if (world.SproutAt(x, y) != NodeKind.None) Title("Broto", "crescendo");
        if (world.PileAt(x, y) is > 0 and var wood) { Title("No chão"); rows.Add(new(Rules.ResourceNames[(int)Resource.Wood], wood.ToString())); }
        if (world.BridgeAt(x, y) == 2) Title("Ponte");
        else if (world.FenceAt(x, y) == 2) Title("Cerca");
        if (world.BloodAt(x, y) > 0) Title("Sangue");

        var ground = world.GroundAt(x, y);
        int speed = world.WalkSpeedAt(x, y), fertility = Rules.Fertility(ground);
        Title(Rules.GroundNames[(int)ground]);
        rows.Add(new("Plantar", fertility > 0 ? $"{fertility}% da velocidade" : "não dá"));
        rows.Add(new("Andar a pé", speed == 0 ? "Impossível" : Times(speed)));
        if (speed > 0) rows.Add(new("A cavalo", Times(speed * 2)));
        if (ground == Ground.Rock) rows.Add(new("Mina", $"{world.MetalAt(x, y)}% metal, {100 - world.MetalAt(x, y)}% pedra"));
        Fill(rows[0].Name, rows[0].Value, rows[1..], 262);

        static string Times(int percent) => percent % 100 == 0 ? $"{percent / 100}x" : $"{percent / 100.0:0.0#}x".Replace('.', ',');
    }
}

/// <summary>Abre sob um recurso da barra de cima: quanto há de cada item daquela categoria, e onde.</summary>
internal sealed class ItemList : HoverPanel
{
    public void ShowMood(World world, int me)
    {
        var mood = world.Players[me].Mood;
        Fill($"Satisfação: {mood}%", Moods.NameOf(mood), [.. world.MoodOf(me).Select(part => new Row(part.Name, part.Value > 0 ? $"+{part.Value}" : part.Value.ToString(), part.Value == 0))], 250);
    }

    public void Show(Planet planet, World world, int me, int resource)
    {
        var player = world.Players[me];
        List<Row> rows = [];
        for (var i = Items.First(resource); i < Items.End(resource); i++)
            if (player.Stock[(Item)i] is > 0 and var amount) rows.Add(new(Items.Names[i], amount.ToString()));
        if (rows.Count == 0) rows.Add(new("Nada guardado", "", true));
        var carried = world.Units.Where(u => u.Owner == me && u.Amount > 0 && (int)u.Carrying == resource).Sum(u => u.Amount);
        if (carried > 0) rows.Add(new("Com os colonos", carried.ToString(), true));
        if (resource == (int)Resource.Wood && world.PiledBy(me) is > 0 and var piled) rows.Add(new("No chão", piled.ToString(), true));
        foreach (var (where, amount) in planet.Elsewhere(player.Key, world.RegionX, world.RegionY, resource)) rows.Add(new(where, amount.ToString(), true));
        Fill($"{Rules.ResourceNames[resource]}: {player.Stock[resource]}/{player.Space}", "", rows, 250);
    }
}
