using System.Collections.Generic;
using Unity.Entities;

namespace BakaDontJaywalk
{
    // Only the first state of each road matters within a stroke. History is
    // deliberately session-local so an undo can never address a different city.
    internal sealed class RuleHistory
    {
        private const int Limit = 32;
        private readonly List<Dictionary<Entity, RoadPart>> edits = new List<Dictionary<Entity, RoadPart>>();
        private Dictionary<Entity, RoadPart> current;
        internal bool CanUndo => edits.Count > 0 || (current != null && current.Count > 0);

        internal void Begin()
        {
            Commit();
            current = new Dictionary<Entity, RoadPart>();
        }

        internal void Record(Entity road, RoadPart before)
        {
            if (current == null) Begin();
            if (!current.ContainsKey(road)) current.Add(road, before);
        }

        internal void Commit()
        {
            if (current != null && current.Count != 0)
            {
                if (edits.Count == Limit) edits.RemoveAt(0);
                edits.Add(current);
            }
            current = null;
        }

        internal Dictionary<Entity, RoadPart> Pop()
        {
            Commit();
            int last = edits.Count - 1;
            var undo = edits[last];
            edits.RemoveAt(last);
            return undo;
        }

        internal void Clear()
        {
            current = null;
            edits.Clear();
        }
    }
}
