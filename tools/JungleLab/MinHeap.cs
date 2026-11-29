// Same binary heap as the plugin's MapLightener.MinHeap.
sealed class MinHeap
{
    private readonly List<float> _p = new();
    private readonly List<int> _v = new();
    public int Count => _v.Count;
    public void Push(float p, int v)
    {
        _p.Add(p); _v.Add(v);
        int i = _v.Count - 1;
        while (i > 0) { int up = (i - 1) / 2; if (_p[up] <= _p[i]) break; Swap(i, up); i = up; }
    }
    public int Pop()
    {
        int top = _v[0], last = _v.Count - 1;
        _p[0] = _p[last]; _v[0] = _v[last];
        _p.RemoveAt(last); _v.RemoveAt(last);
        int i = 0;
        while (true)
        {
            int l = i * 2 + 1, r = l + 1, m = i;
            if (l < _v.Count && _p[l] < _p[m]) m = l;
            if (r < _v.Count && _p[r] < _p[m]) m = r;
            if (m == i) break;
            Swap(i, m); i = m;
        }
        return top;
    }
    private void Swap(int a, int b) { (_p[a], _p[b]) = (_p[b], _p[a]); (_v[a], _v[b]) = (_v[b], _v[a]); }
}
