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
}
