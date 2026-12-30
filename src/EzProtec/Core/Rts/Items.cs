using System.Collections;

namespace EzProtec.Core.Rts;

/// <summary>Juntos por categoria, na ordem de <see cref="Resource"/>. Vai para o save: item novo pede versão nova.</summary>
public enum Item : byte { Provisions, Berries, Fruit, Crops, Fish, Meat, Milk, Eggs, Wood, Stone, Metal, Leather, Wool }

public static class Items
{
    public static readonly string[] Names = ["Mantimentos", "Frutas silvestres", "Frutas do pomar", "Colheita", "Peixe", "Carne", "Leite", "Ovos", "Madeira", "Pedra", "Metal", "Couro", "Lã"];
    public static int Count => Names.Length;

    private static readonly int[] Starts = [0, 8, 9, 10, 11, 13];
    public static int First(int resource) => Starts[resource];
    public static int End(int resource) => Starts[resource + 1];

    public static Resource Of(Item item) => item < Item.Wood ? Resource.Food : item switch { Item.Wood => Resource.Wood, Item.Stone => Resource.Stone, Item.Metal => Resource.Metal, _ => Resource.Hide };

    /// <summary>O que representa a categoria quando não se sabe de onde veio.</summary>
    public static Item Basic(Resource resource) => (Item)Starts[(int)resource];

    public static Item From(NodeKind node) => node switch
    {
        NodeKind.Berry => Item.Berries, NodeKind.Fruit => Item.Fruit, NodeKind.Fish => Item.Fish, NodeKind.Stone => Item.Stone, NodeKind.Metal => Item.Metal, _ => Item.Wood,
    };

    public static Item From(AnimalKind animal) => animal switch { AnimalKind.Chicken => Item.Eggs, AnimalKind.Sheep => Item.Wool, _ => Item.Milk };

    /// <summary>Primeiro o que estragaria antes; os mantimentos, que duram, ficam para o fim.</summary>
    internal static readonly Item[] Spending = [Item.Fish, Item.Meat, Item.Milk, Item.Eggs, Item.Berries, Item.Fruit, Item.Crops, Item.Provisions, Item.Wood, Item.Stone, Item.Metal, Item.Leather, Item.Wool];
}

/// <summary>Itens guardados. Custos e fome contam por categoria (<see cref="Resource"/>); aqui se sabe também quanto há de cada item.</summary>
public sealed class Stock : IEnumerable<int>
{
    public const int MaxItem = 100_000_000;
    private readonly int[] _items = new int[Items.Count];

    public int Length => 5;
    public int this[Item item] => _items[(int)item];

    /// <summary>Total da categoria. Diminuir gasta na ordem de <see cref="Items.Spending"/>; aumentar põe o item básico dela.</summary>
    public int this[int resource]
    {
        get
        {
            var sum = 0;
            for (var i = Items.First(resource); i < Items.End(resource); i++) sum += _items[i];
            return sum;
        }
        set
        {
            var change = value - this[resource];
            if (change > 0) Add(Items.Basic((Resource)resource), change); else if (change < 0) Take(resource, -change, null);
        }
    }

    public void Add(Item item, int amount) => _items[(int)item] = Math.Clamp(_items[(int)item] + amount, 0, MaxItem);

    /// <summary>Tira da categoria e, se houver destino, leva os mesmos itens para lá.</summary>
    internal void Take(int resource, int amount, Stock? into)
    {
        foreach (var item in Items.Spending)
        {
            if ((int)Items.Of(item) != resource) continue;
            var part = Math.Min(amount, _items[(int)item]);
            _items[(int)item] -= part;
            into?.Add(item, part);
            amount -= part;
        }
    }

    /// <summary>Uma refeição, entre o que é permitido (um bit por <see cref="Item"/>).</summary>
    internal bool Eat(int diet)
    {
        foreach (var item in Items.Spending)
            if (Items.Of(item) == Resource.Food && _items[(int)item] > 0 && (diet >> (int)item & 1) != 0) { _items[(int)item]--; return true; }
        return false;
    }

    internal void AddAll(Stock other) { for (var i = 0; i < _items.Length; i++) Add((Item)i, other._items[i]); }
    public void Clear() => Array.Clear(_items);

    internal void Write(System.IO.BinaryWriter w) { foreach (var amount in _items) w.Write(amount); }

    internal void Read(System.IO.BinaryReader r) { for (var i = 0; i < _items.Length; i++) _items[i] = World.Range(r.ReadInt32(), 0, MaxItem); }

    public IEnumerator<int> GetEnumerator() { for (var i = 0; i < Length; i++) yield return this[i]; }
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
