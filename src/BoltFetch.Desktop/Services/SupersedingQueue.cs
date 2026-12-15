namespace BoltFetch.Desktop.Services;

/// <summary>
/// Faz 28 revize 1: bekleyen istek kuyruğu; "onay" türü bir istek eklenince kuyruktaki eski onay istekleri düşer (iptal sayılır),
/// böylece art arda gelen yakalamalarda yalnız sonuncusu kalır. UI iş parçacığında kullanılır (App.Pump).
/// </summary>
public sealed class SupersedingQueue<T>(Func<T, bool> isSupersedable)
{
    private readonly LinkedList<T> _items = new();

    public int Count => _items.Count;

    public T Peek() => _items.First!.Value;

    public T Dequeue()
    {
        var item = _items.First!.Value;
        _items.RemoveFirst();
        return item;
    }

    public void Clear() => _items.Clear();

    /// <summary>Ekler. Yeni öğe supersedable ise kuyruktaki eski supersedable öğeler silinir; silinen sayısı döner (sayaçlar için).</summary>
    public int Enqueue(T item)
    {
        var dropped = 0;
        if (isSupersedable(item))
        {
            for (var node = _items.First; node is not null;)
            {
                var next = node.Next;
                if (isSupersedable(node.Value))
                {
                    _items.Remove(node);
                    dropped++;
                }

                node = next;
            }
        }

        _items.AddLast(item);
        return dropped;
    }
}
