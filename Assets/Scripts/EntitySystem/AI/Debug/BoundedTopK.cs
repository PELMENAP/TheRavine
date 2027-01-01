// Keeps the K highest-scoring items offered since the last Clear, highest first. One Offer is O(K); storage is
// two arrays of K allocated at construction. Equal scores keep the order of arrival; a NaN score ranks last.
public sealed class BoundedTopK<T>
{
    private readonly T[] _items;
    private readonly float[] _scores;
    private int _count;

    public BoundedTopK(int capacity)
    {
        int k = capacity < 1 ? 1 : capacity;
        _items = new T[k];
        _scores = new float[k];
    }

    public int Capacity => _items.Length;
    public int Count => _count;

    public T ItemAt(int rank) => _items[rank];
    public float ScoreAt(int rank) => _scores[rank];

    public void Clear()
    {
        System.Array.Clear(_items, 0, _count);
        _count = 0;
    }

    public void Offer(T item, float score)
    {
        if (float.IsNaN(score)) score = float.NegativeInfinity;

        int at = _count;
        if (_count == _items.Length)
        {
            if (!(score > _scores[_count - 1])) return;
            at = _count - 1;
        }
        else _count++;

        while (at > 0 && _scores[at - 1] < score)
        {
            _items[at] = _items[at - 1];
            _scores[at] = _scores[at - 1];
            at--;
        }
        _items[at] = item;
        _scores[at] = score;
    }
}
