using System;
using Colossal.Serialization.Entities;
using Game.Net;
using Unity.Entities;

namespace BakaDontJaywalk
{
    [Flags]
    public enum RoadPart : byte { None = 0, Interior = 1, Start = 2, End = 4 }

    // Stored on the road, never on the short-lived pedestrian lanes.
    public struct CrossingRestriction : IComponentData, ISerializable
    {
        public RoadPart Parts;
        public void Serialize<T>(T writer) where T : IWriter => writer.Write((byte)Parts);
        public void Deserialize<T>(T reader) where T : IReader
        {
            reader.Read(out byte parts);
            Parts = (RoadPart)parts;
        }
    }

    internal readonly struct Target
    {
        internal static readonly RoadPart[] AllParts = { RoadPart.Start, RoadPart.End, RoadPart.Interior };
        public readonly Entity Road;
        public readonly RoadPart Part;
        public Target(Entity road, RoadPart part) { Road = road; Part = part; }
        public bool Valid => Road != Entity.Null && Part != RoadPart.None;
        public bool Matches(Target other) => Valid && Road == other.Road && Part == other.Part;

        public Entity Owner(EntityManager em)
        {
            Edge edge = em.GetComponentData<Edge>(Road);
            if (Part == RoadPart.Start) return edge.m_Start;
            if (Part == RoadPart.End) return edge.m_End;
            return Road;
        }
    }
}
