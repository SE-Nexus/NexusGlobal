using NexusAPI.ConfigAPI;
using NexusAPI.Utilities;
using NGPlugin.BoundarySystem.Sectors;
using System;
using System.Collections.Generic;
using System.Linq;
using VRageMath;

namespace NGPlugin.Config
{
    public class ClusterAPI
    {
        private ClusterData _data;

        public ClusterAPI(ClusterData data)
        {
            this._data = data;
        }

        public List<ServerAPI> ChildServers { get; set; } = new List<ServerAPI>();

        public List<SectorAPI> ChildSectors { get; set; } = new List<SectorAPI>();

        public SectorAPI GeneralSector { get; set; }

        public TreeNode<SectorAPI> SectorTree { get; set; }

        public byte ClusterID => _data.ClusterID;

        public string ClusterName => _data.ClusterName;


        public ushort GeneralSectorID => _data.GeneralSectorID;

        public byte SyncGroup => _data.SyncGroup;

        /// <summary>
        /// Finds one of this cluster's sectors by its ID or name.
        /// </summary>
        public bool TryFindSector(string idOrName, out SectorAPI sector)
        {
            sector = null;
            if (ushort.TryParse(idOrName, out ushort id))
                sector = ChildSectors.FirstOrDefault(x => x.SectorID == id);

            if (sector == null)
                sector = ChildSectors.FirstOrDefault(x => string.Equals(x.SectorName, idOrName, StringComparison.OrdinalIgnoreCase));

            return sector != null;
        }

        /// <summary>
        /// Finds a position that belongs to the given sector and not to a sector inside it. Tries near the edge first, as
        /// the center is often inside a planet.
        /// </summary>
        public bool TryGetOpenPosition(SectorAPI sector, out Vector3D position)
        {
            Vector3D[] directions = { Vector3D.Right, Vector3D.Left, Vector3D.Up, Vector3D.Down, Vector3D.Forward, Vector3D.Backward };
            BoundingSphereD sphere = sector.GetMaxBoundingSphereInside();

            //A general sector without a size covers everything, so go outside of all other sectors
            bool isEndless = sector == GeneralSector && sphere.Radius <= 0;
            double[] distances = { sphere.Radius * 0.9, sphere.Radius * 0.5, 0 };
            if (isEndless)
            {
                double farthest = 0;
                foreach (SectorAPI other in ChildSectors.Where(x => x != sector))
                {
                    BoundingSphereD otherSphere = other.GetMaxBoundingSphereInside();
                    farthest = Math.Max(farthest, Vector3D.Distance(sphere.Center, otherSphere.Center) + otherSphere.Radius);
                }

                distances = new double[] { farthest + 10000, (farthest + 10000) * 2 };
            }

            foreach (double distance in distances)
            {
                foreach (Vector3D direction in directions)
                {
                    position = sphere.Center + direction * distance;
                    if (!isEndless && !sector.Contains(position))
                        continue;

                    if (!IsInsideOtherSector(sector, position))
                        return true;
                }
            }

            position = Vector3D.Zero;
            return false;
        }

        //Sectors around the given sector do not count
        private bool IsInsideOtherSector(SectorAPI sector, Vector3D position)
        {
            return ChildSectors.Any(x => x != sector && x != GeneralSector && x.Contains(position) && x.Contains(sector) != ContainmentType.Contains);
        }

        public ClusterData GetData()
        {
            return _data;
        }
    }
}
