using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using EzProtec.Core;
using EzProtec.UI;
using Xunit;

namespace EzProtec.Tests;

public sealed class PhotoTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ezprotec-tests-" + Guid.NewGuid().ToString("N"));
    private readonly List<ChatNode> _nodes = [];

    public void Dispose()
    {
        foreach (var node in _nodes) node.Dispose();
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private (ChatStore Store, ChatNode Node, string Id) User(string name)
    {
        var store = ChatStore.Open(Path.Combine(_root, name), "1234");
        store.MyName = name;
        var node = new ChatNode(store);
        node.Start(0, false);
        _nodes.Add(node);
        return (store, node, store.Identity.Id);
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 400 && !condition(); i++) await Task.Delay(50);
        Assert.True(condition(), "condição não atingida a tempo");
    }

    private static byte[] Jpeg(int side, Color color)
    {
        using var bitmap = new Bitmap(side, side);
        using (var g = Graphics.FromImage(bitmap)) g.Clear(color);
        using var data = new MemoryStream();
        bitmap.Save(data, ImageFormat.Jpeg);
        return data.ToArray();
    }

    [Fact]
    public async Task Foto_chega_ao_conectar_e_de_novo_ao_trocar_ou_remover()
    {
        var (_, a, ida) = User("ana"); var (_, b, idb) = User("beto");
        var got = new List<(string Id, byte[] Data)>();
        b.PhotoReceived += (id, data) => { lock (got) got.Add((id, data)); };
        var returned = 0;
        a.PhotoReceived += (_, _) => Interlocked.Increment(ref returned);
        byte[] first = Jpeg(100, Color.Red), second = Jpeg(100, Color.Blue);
        await a.SetPhotoAsync(first); // ainda sem ninguém on-line
        await a.ConnectAsync(new IPEndPoint(IPAddress.Loopback, b.TcpPort));
        await Until(() => got.Count == 1);
        await a.SetPhotoAsync(second);
        await a.SetPhotoAsync([]);
        await Until(() => got.Count == 3);
        Assert.All(got, g => Assert.Equal(ida, g.Id));
        Assert.Equal(first, got[0].Data);
        Assert.Equal(second, got[1].Data);
        Assert.Empty(got[2].Data);
        Assert.Equal(0, returned); // Beto nunca definiu a dele

        // A maior foto permitida passa, e a conversa segue funcionando.
        await a.SetPhotoAsync(new byte[ChatNode.MaxPhoto]);
        await Until(() => got.Count == 4);
        Assert.Equal(ChatNode.MaxPhoto, got[3].Data.Length);
        await Assert.ThrowsAsync<ArgumentException>(() => a.SetPhotoAsync(new byte[ChatNode.MaxPhoto + 1]));
        Assert.True(a.IsOnline(idb) && b.IsOnline(ida));
    }

    [Fact]
    public void Foto_recebida_so_e_aberta_se_a_pessoa_for_conhecida()
    {
        var (store, _, _) = User("ana");
        var avatars = new Avatars(store);
        string friend = new('a', 64), stranger = new('b', 64), member = new('c', 64);
        foreach (var id in (string[])[friend, stranger, member]) { store.Upsert(id, "x", null); avatars.Receive(id, Jpeg(200, Color.Red)); }
        store.AddContact(friend);
        store.CreateGroup("G", [member]);
        Assert.NotNull(avatars.Photo(friend));
        Assert.NotNull(avatars.Photo(member));
        Assert.Null(avatars.Photo(stranger));
        store.AddContact(stranger);
        Assert.NotNull(avatars.Photo(stranger)); // passou a valer sem precisar reenviar

        avatars.Receive(friend, [1, 2, 3]); // não é imagem: fica a de antes
        Assert.NotNull(avatars.Photo(friend));
        avatars.Receive(friend, Jpeg(1100, Color.Red)); // grande demais para uma foto de perfil
        Assert.Null(avatars.Photo(friend));
        avatars.Receive(friend, Jpeg(200, Color.Red));
        Assert.NotNull(avatars.Photo(friend));
        avatars.Receive(friend, []);
        Assert.Null(avatars.Photo(friend));

        foreach (var path in Directory.GetFiles(store.Folder, "foto-*", SearchOption.AllDirectories))
            Assert.Equal(-1, File.ReadAllBytes(path).AsSpan().IndexOf("JFIF"u8)); // cifrada no disco
        avatars.DisposeAll();
    }

    [Fact]
    public void Foto_do_usuario_e_reduzida_para_o_envio()
    {
        var (store, _, id) = User("ana");
        var avatars = new Avatars(store);
        Assert.Empty(avatars.ForSending());
        using var noisy = new Bitmap(Avatars.Side, Avatars.Side); // o pior caso para o JPEG
        var random = new Random(1);
        for (var y = 0; y < noisy.Height; y++) for (var x = 0; x < noisy.Width; x++) noisy.SetPixel(x, y, Color.FromArgb(random.Next(256), random.Next(256), random.Next(256)));
        avatars.Set(id, noisy);
        Assert.InRange(avatars.ForSending().Length, 1000, ChatNode.MaxPhoto);
        avatars.DisposeAll();
    }

    private static Task Connect(ChatNode a, ChatNode b) => a.ConnectAsync(new IPEndPoint(IPAddress.Loopback, b.TcpPort));

    [Fact]
    public async Task Foto_do_grupo_fica_igual_para_todos()
    {
        var (sa, a, ida) = User("ana"); var (sb, b, idb) = User("beto"); var (sc, c, idc) = User("caio"); var (se, e, ide) = User("eva");
        byte[] red = Jpeg(100, Color.Red), blue = Jpeg(100, Color.Blue);
        await Connect(a, b); await Connect(b, e);
        sa.Upsert(idc, "caio", null);
        var id = a.CreateGroup("G", [idb, idc]).Id;
        a.SetGroupPhoto(id, red);
        await Until(() => sb.GroupPhoto(id)?.Data.SequenceEqual(red) == true);

        // Caio só alcança Beto, que repassa a foto escolhida pela Ana.
        await Connect(b, c);
        await Until(() => sc.GroupPhoto(id)?.Data.SequenceEqual(red) == true);

        // Quem não criou o grupo também troca, e a foto dá a volta por Beto até a Ana.
        c.SetGroupPhoto(id, blue);
        await Until(() => sa.GroupPhoto(id)!.Data.SequenceEqual(blue) && sb.GroupPhoto(id)!.Data.SequenceEqual(blue));
        a.SetGroupPhoto(id, []);
        await Until(() => sb.GroupPhoto(id)!.Data.Length == 0 && sc.GroupPhoto(id)!.Data.Length == 0);
        Assert.Equal(3, ChatStore.Open(sc.Folder, "1234").GroupPhoto(id)!.Revision); // continua valendo ao reabrir

        // Eva está conectada, mas não participa: não recebe nem consegue trocar.
        Assert.Null(se.GroupPhoto(id));
        Assert.Throws<InvalidOperationException>(() => e.SetGroupPhoto(id, red));
        Assert.True(b.IsOnline(ida) && b.IsOnline(idc) && b.IsOnline(ide));
    }

    [Fact]
    public async Task Foto_do_grupo_trocada_com_todos_desligados_converge_ao_conectar()
    {
        var (sa, a, _) = User("ana"); var (sb, b, idb) = User("beto");
        await Connect(a, b);
        var id = a.CreateGroup("G", [idb]).Id;
        await Until(() => sb.FindGroup(id) is not null);
        a.Dispose(); b.Dispose();
        sa.SetGroupPhoto(id, Jpeg(100, Color.Red)); // as duas são a primeira troca
        sb.SetGroupPhoto(id, Jpeg(100, Color.Blue));
        var expected = string.CompareOrdinal(sa.GroupPhoto(id)!.Hash, sb.GroupPhoto(id)!.Hash) > 0 ? sa.GroupPhoto(id)!.Hash : sb.GroupPhoto(id)!.Hash;
        ChatNode a2 = new(sa), b2 = new(sb);
        a2.Start(0, false); b2.Start(0, false);
        _nodes.Add(a2); _nodes.Add(b2);
        await Connect(a2, b2);
        await Until(() => sa.GroupPhoto(id)!.Hash == expected && sb.GroupPhoto(id)!.Hash == expected);

        // Quem sai apaga a foto; ao ser adicionado de novo, na mesma conexão, recebe a atual.
        b2.LeaveGroup(id);
        Assert.Null(sb.GroupPhoto(id));
        await Until(() => !sa.FindGroup(id)!.Has(idb) && !sb.FindGroup(id)!.Has(idb));
        a2.UpdateGroup(id, "G", [idb]);
        await Until(() => sb.GroupPhoto(id)?.Hash == expected);
    }

    [Fact]
    public void Foto_do_grupo_antiga_ou_com_revisao_absurda_e_recusada()
    {
        var (store, _, _) = User("ana");
        var id = store.CreateGroup("G", []).Id;
        byte[] red = Jpeg(100, Color.Red), blue = Jpeg(100, Color.Blue);
        Assert.True(store.AcceptGroupPhoto(id, new GroupPhoto(5, red)));
        Assert.False(store.AcceptGroupPhoto(id, new GroupPhoto(5, red)));
        Assert.False(store.AcceptGroupPhoto(id, new GroupPhoto(4, blue)));
        Assert.False(store.AcceptGroupPhoto(id, new GroupPhoto(int.MaxValue, blue))); // travaria as próximas trocas
        store.SetGroupPhoto(id, blue);
        Assert.Equal(6, store.GroupPhoto(id)!.Revision);
        foreach (var path in Directory.GetFiles(store.Folder, "foto-*", SearchOption.AllDirectories))
            Assert.Equal(-1, File.ReadAllBytes(path).AsSpan().IndexOf("JFIF"u8)); // cifrada no disco
    }

    [Fact]
    public void Foto_do_grupo_ocupada_por_outro_programa_nao_se_perde()
    {
        var (first, _, _) = User("ana");
        var id = first.CreateGroup("G", []).Id;
        byte[] red = Jpeg(100, Color.Red), blue = Jpeg(100, Color.Blue);
        Assert.True(first.AcceptGroupPhoto(id, new GroupPhoto(7, red)));
        var store = ChatStore.Open(first.Folder, "1234");
        var avatars = new Avatars(store);
        var path = Path.Combine(store.Folder, "arquivos", $"foto-grupo-{id}.dat");
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Null(store.GroupPhoto(id));
            Assert.Null(avatars.Photo(id));
            Assert.Throws<IOException>(() => store.SetGroupPhoto(id, blue)); // sairia como revisão 1
            Assert.False(store.AcceptGroupPhoto(id, new GroupPhoto(3, blue))); // antiga
        }
        Assert.Equal(7, store.GroupPhoto(id)!.Revision);
        Assert.NotNull(avatars.Photo(id));
        store.SetGroupPhoto(id, blue);
        Assert.Equal(8, store.GroupPhoto(id)!.Revision);
        avatars.DisposeAll();

        // Estragado de vez, não impede uma foto nova.
        File.WriteAllBytes(path, new byte[10]);
        store = ChatStore.Open(first.Folder, "1234");
        store.SetGroupPhoto(id, red);
        Assert.Equal(red, store.GroupPhoto(id)!.Data);
    }

    [Fact]
    public void Foto_de_grupo_escolhida_antes_so_e_enviada_quando_o_usuario_quer()
    {
        var (store, node, _) = User("ana");
        var id = store.CreateGroup("G", []).Id;
        using (var old = new MemoryStream(Jpeg(200, Color.Red)))
            store.WriteSealed(Path.Combine(store.Folder, "arquivos", $"foto-{id}.dat"), "photo:" + id, old.ToArray());
        var avatars = new Avatars(store);
        avatars.GroupChosen += node.SetGroupPhoto;
        node.GroupPhotoChanged += avatars.Forget;
        Assert.True(avatars.IsLocalOnly(id));
        Assert.NotNull(avatars.Photo(id));
        Assert.Null(store.GroupPhoto(id));

        using (var square = new Bitmap(Avatars.Side, Avatars.Side)) avatars.Set(id, square);
        Assert.False(avatars.IsLocalOnly(id));
        Assert.NotNull(avatars.Photo(id));
        Assert.InRange(store.GroupPhoto(id)!.Data.Length, 100, ChatNode.MaxPhoto);
        node.SetGroupPhoto(id, []); // removida: a antiga não reaparece
        Assert.Null(avatars.Photo(id));
        avatars.DisposeAll();
    }
}
