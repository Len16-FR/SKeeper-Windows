using System;
using System.Collections.Generic;
using System.Drawing;

namespace SKeeper
{
    // Petit cache LRU d'images (le plus récemment utilisé est conservé) : borne la mémoire de la
    // galerie, même avec des milliers de captures. Une image évincée est libérée immédiatement.
    // Non thread-safe : à utiliser depuis le seul thread d'interface.
    internal sealed class BitmapLru : IDisposable
    {
        private readonly int _capacity;
        private readonly Dictionary<string, LinkedListNode<KeyValuePair<string, Bitmap>>> _map;
        private readonly LinkedList<KeyValuePair<string, Bitmap>> _order; // premier = le plus récent

        public BitmapLru(int capacity)
        {
            if (capacity < 1) capacity = 1;
            _capacity = capacity;
            _map = new Dictionary<string, LinkedListNode<KeyValuePair<string, Bitmap>>>(StringComparer.OrdinalIgnoreCase);
            _order = new LinkedList<KeyValuePair<string, Bitmap>>();
        }

        public int Count { get { return _map.Count; } }

        public Bitmap Get(string key)
        {
            LinkedListNode<KeyValuePair<string, Bitmap>> node;
            if (!_map.TryGetValue(key, out node)) return null;

            if (node != _order.First)
            {
                _order.Remove(node);
                _order.AddFirst(node);
            }
            return node.Value.Value;
        }

        public bool Contains(string key)
        {
            return _map.ContainsKey(key);
        }

        // Prend possession de l'image (elle sera libérée à l'éviction ou au remplacement).
        public void Put(string key, Bitmap bmp)
        {
            LinkedListNode<KeyValuePair<string, Bitmap>> existing;
            if (_map.TryGetValue(key, out existing))
            {
                _order.Remove(existing);
                _map.Remove(key);
                if (!ReferenceEquals(existing.Value.Value, bmp)) existing.Value.Value.Dispose();
            }

            var node = new LinkedListNode<KeyValuePair<string, Bitmap>>(new KeyValuePair<string, Bitmap>(key, bmp));
            _order.AddFirst(node);
            _map[key] = node;

            while (_map.Count > _capacity)
            {
                LinkedListNode<KeyValuePair<string, Bitmap>> last = _order.Last;
                _order.RemoveLast();
                _map.Remove(last.Value.Key);
                last.Value.Value.Dispose();
            }
        }

        public void Clear()
        {
            foreach (KeyValuePair<string, Bitmap> kv in _order) kv.Value.Dispose();
            _order.Clear();
            _map.Clear();
        }

        public void Dispose()
        {
            Clear();
        }
    }
}
