using NexusAPI.ConfigAPI;
using NexusAPI.Networking;
using NexusAPI.Utilities;
using NGPlugin.BoundarySystem.Sectors;
using NGPlugin.Config;
using NLog;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows.Media;
using VRageMath;

namespace NGPlugin.BoundarySystem
{
    public static class RegionHandler
    {
        private static readonly Logger Log = LogManager.GetCurrentClassLogger();
        private static byte thisServerID { get { return Main.Config.ServerID; } }


        public static ServerAPI ThisServer { get; set; }

        public static ClusterAPI ThisCluster;


        public static bool isSectored { get { return ThisServer.SectorType == ServerType.SyncedSectored; } }

        public static bool isSynced { get { return ThisServer.SectorType == ServerType.SyncedSectored || ThisServer.SectorType == ServerType.SyncedNonSectored; } }

        public static bool IsLobby { get; set; } = false;



        public static List<ClusterAPI> clusterAPIs => ControllerConfig.clusterAPIs;

        public static List<ServerAPI> serverAPIs => ControllerConfig.serverAPIs;

        public static List<SectorAPI> sectorAPIs => ControllerConfig.sectorAPIs;

        public static List<ConfigGroupData> configGroupAPIs => ControllerConfig.configGroupAPIs;

       


        public static void SetupRegions()
        {
            //Go back through this and setup non sectored instances



            Log.Info($"Received: [Clusters] - {clusterAPIs.Count} | [Servers] - {serverAPIs.Count} | [Sectors] - {sectorAPIs.Count}", Brushes.Coral);
            organizeData();


            //Check to see if the general sector has a size and contains all children
            if(isSectored && ThisCluster.SectorTree.Data is SphereSector sphere && sphere.Size > 0)
            {
                foreach (var child in ThisCluster.SectorTree.Children)
                {
                    if(sphere.Contains(child.Data) != ContainmentType.Contains)
                    {
                        throw new Exception($"{child.Data.SectorName} doesnt not exist inside the general sector!");
                    }
                }
            }


            if (ThisServer == null)
                throw new Exception($"Failed to find configured server with ID of {thisServerID}!");

            if((ThisServer.ChildSectors == null || ThisServer.ChildSectors.Count == 0) && ThisServer.SectorType == ServerType.SyncedSectored)
                throw new Exception($"This server is sectored but has not sectors associated with it!");


            Log.Info($"This Server: [{ThisServer.ServerID}] - {ThisServer.Name} | isSectored: {isSectored} isSynced: {isSynced} | isLobby: {IsLobby}", Brushes.Coral);
            NetSubscriber.MessageFilter = IsMessageForThisGroup;
            Log.Info($"This Server's Sync Group: {ThisServer.SyncGroup}", Brushes.Coral);
            Log.Info($"This Server's Sector count: {ThisServer.ChildSectors.Count}", Brushes.Coral);

            if (isSectored)
            {
                Log.Info($"This Cluster: [{ThisServer.ParentCluster.ClusterID}] - {ThisServer.ParentCluster.ClusterName}", Brushes.Coral);
            }
        }

        private static void organizeData()
        {
            //Start with sectors
            foreach (SectorAPI sector in sectorAPIs)
            {
                sector.ParentServer = serverAPIs.FirstOrDefault(x => x.ServerID == sector.OnServerID);

                if (sector.ParentServer == null)
                    throw new Exception($"Sector {sector.SectorName} missing configured server {sector.OnServerID}");

                if (sector.ParentServer.SectorType == ServerType.NonSyncedNonSectored || sector.ParentServer.SectorType == ServerType.SyncedNonSectored || sector.ParentServer.SectorType == ServerType.StartSyncedNonSectored)
                    throw new Exception($"Sector {sector.SectorName} cannont be assigned to Server {sector.ParentServer.ServerID} as it is a non-sectored server!");


                foreach (SectorAPI othersector in sectorAPIs)
                {
                    if (sector.SectorID == othersector.SectorID)
                        continue;

                    //Different clusters are separate space, so their sectors can overlap
                    if (serverAPIs.FirstOrDefault(x => x.ServerID == othersector.OnServerID)?.OnClusterID != sector.ParentServer.OnClusterID)
                        continue;

                    if (sector.Contains(othersector) == ContainmentType.Intersects && othersector.Contains(sector) == ContainmentType.Intersects)
                    {
                        Log.Warn($"{sector.SectorName} INTERSECTS {othersector.SectorName}! CHECK SPACING BEFORE CONTINUING!");
                    }
                }




                //Add the sector into its found servers
                sector.ParentServer.ChildSectors.Add(sector);
            }

            //Do servers
            foreach (ServerAPI server in serverAPIs)
            {
                //Check if this server is a lobby
                if (server.LobbyServerID == thisServerID)
                    IsLobby = true;

                //If we have a cluster
                if(server.OnClusterID != 0)
                {
                    server.ParentCluster = clusterAPIs.FirstOrDefault(x => x.ClusterID == server.OnClusterID);
                    server.ParentCluster.ChildServers.Add(server);
                }

                if (server.ServerID == thisServerID)
                {
                    ThisCluster = server.ParentCluster;
                    ThisServer = server;
                }

                //if (server.SectorType == ServerType.NonSyncedNonSectored || server.SectorType == ServerType.SyncedNonSectored || server.SectorType == ServerType.StartSyncedNonSectored)
            }

            //Lastly do clusters
            foreach (ClusterAPI cluster in clusterAPIs)
            {
                if (cluster.GeneralSectorID == 0)
                    throw new Exception($"Cluster {cluster.ClusterName} cannot have empty general sector!");

                cluster.GeneralSector = sectorAPIs.FirstOrDefault(x => x.SectorID == cluster.GeneralSectorID);

                if (cluster.GeneralSector == null)
                    throw new Exception($"Cluster {cluster.ClusterName} cannot find sector of ID {cluster.GeneralSectorID}");

                //Loop through all of its child servers and merge their sectors into the master cluster list
                foreach (ServerAPI server in cluster.ChildServers)
                {
                    cluster.ChildSectors.AddRange(server.ChildSectors);
                }


                //Create root tree node of our defined general sector
                cluster.SectorTree = new TreeNode<SectorAPI>(cluster.GeneralSector);

                //Compute sector levels
                foreach (SectorAPI sector in cluster.ChildSectors)
                    sector.ComputeLevel(cluster.ChildSectors);

                cluster.GeneralSector.MakeGeneralSector();

                //This has now sorted all regions by size (Largest to Smallest)
                cluster.ChildSectors.Sort(CompareSectorLevel);
                for (int i = 0; i < cluster.ChildSectors.Count(); i++)
                {
                    //Skip the general sector. (We are already using this in root)
                    SectorAPI sector = cluster.ChildSectors[i];
                    if (sector.SectorID == cluster.GeneralSector.SectorID)
                        continue;


                    //Loop through existing sector tree to determine if current sector is inside
                    IEnumerable<TreeNode<SectorAPI>> ParentList = cluster.SectorTree.Where(x => x.Data.Contains(sector) == ContainmentType.Contains);

                    //If Parent not found, add child directly to sector tree
                    if (ParentList == null || ParentList.Count() == 0)
                    {
                        cluster.SectorTree.AddChild(sector);
                    }
                    else
                    {

                        //Should always be the last (Smallest sector that it fits inside)
                        TreeNode<SectorAPI> Parent = ParentList.OrderByDescending(x => x.Data.ContainsCount).Last();
                        Parent.AddChild(sector);
                    }
                }
            
                Log.Info($"The following is the treeview of {cluster.ClusterName}: ", Brushes.DeepSkyBlue);
                foreach (TreeNode<SectorAPI> node in cluster.SectorTree)
                {
                    string indent = CreateIndent(node.Level);
                    Log.Info(indent + node.Data, Brushes.DeepSkyBlue);
                }

            }
        }

        private static int CompareSectorLevel(SectorAPI a, SectorAPI b)
        {
            int result = b.ContainsCount.CompareTo(a.ContainsCount);
            if (result == 0)
                return 1;
            return result;

        }



        /// <summary>
        /// Returns true if valid smallest sector. False if we are outside of root sector
        /// </summary>
        /// <param name="position"></param>
        /// <param name="SmallestNode"></param>
        /// <param name="HighLevel"></param>
        /// <returns></returns>
        public static bool TryGetSmallestSector(Vector3D position, out TreeNode<SectorAPI> SmallestNode, TreeNode<SectorAPI> HighLevel = null)
        {
            SmallestNode = null;

            if (ThisCluster.ChildSectors == null)
                return false;

            //By default the Highest level should be the general sector
            if (HighLevel == null)
                HighLevel = ThisCluster.SectorTree;

            Queue<TreeNode<SectorAPI>> queue = new Queue<TreeNode<SectorAPI>>();
            queue.Enqueue(HighLevel);

            int LowestLevel = 0;
            while (queue.Count > 0)
            {
                TreeNode<SectorAPI> current = queue.Dequeue();

                //Check if Inside
                bool IsInside = current.Data.Contains(position);
                bool IsHighLevel = current.Data.SectorID == ThisCluster.SectorTree.Data.SectorID;

                
                if (IsInside || IsHighLevel)
                {
                    if (IsInside)
                    {
                        SmallestNode = current;
                        LowestLevel = current.Level;
                    }

                    foreach (TreeNode<SectorAPI> child in current.Children)
                    {
                        queue.Enqueue(child);
                    }
                }
            }


            //If we are outside of General Sector
            if(SmallestNode == null && HighLevel.Data == ThisCluster.SectorTree.Data)
            {
                if(ThisCluster.GeneralSector is SphereSector sphere)
                {
                    if (sphere.Size == 0)
                    {
                        SmallestNode = ThisCluster.SectorTree;
                        return true;
                    }
                    else
                    {
                        return false;
                    }
                }

                return false;
            }


            return SmallestNode != null;
        }

        public static bool TryGetSmallestSector(SectorAPI volume, out TreeNode<SectorAPI> SmallestNode, TreeNode<SectorAPI> HighLevel = null)
        {
            SmallestNode = null;

            if (ThisCluster.ChildSectors == null)
                return false;

            //By default the Highest level should be the general sector
            if (HighLevel == null)
                HighLevel = ThisCluster.SectorTree;

            Queue<TreeNode<SectorAPI>> queue = new Queue<TreeNode<SectorAPI>>();
            queue.Enqueue(HighLevel);

            int LowestLevel = 0;
            while (queue.Count > 0)
            {
                TreeNode<SectorAPI> current = queue.Dequeue();

                //Check if Inside
                bool IsInside = current.Data.Contains(volume) != ContainmentType.Disjoint;
                bool IsHighLevel = current.Data.SectorID == ThisCluster.SectorTree.Data.SectorID;


                if (IsInside || IsHighLevel)
                {
                    if (IsInside)
                    {
                        SmallestNode = current;
                        LowestLevel = current.Level;
                    }

                    foreach (TreeNode<SectorAPI> child in current.Children)
                    {
                        queue.Enqueue(child);
                    }
                }
            }


            //If we are outside of General Sector
            if (SmallestNode == null && HighLevel.Data == ThisCluster.SectorTree.Data)
            {
                if (ThisCluster.GeneralSector is SphereSector sphere)
                {
                    if (sphere.Size == 0)
                    {
                        SmallestNode = ThisCluster.SectorTree;
                        return true;
                    }
                    else
                    {
                        return false;
                    }
                }

                return false;
            }


            return SmallestNode != null;
        }

        public static SectorAPI getParentSector(SectorAPI CurrentSector)
        {
            TreeNode<SectorAPI> node = RegionHandler.ThisCluster.SectorTree.FindTreeNode( x => x.Data.SectorID == CurrentSector.SectorID);

            if (node == null || node.Parent == null)
                return null;

            return node.Parent.Data; 
        }


        public static SectorAPI GetNearestSector(Vector3D position, ServerAPI onSever = null)
        {
            //Only check the OnServer if its not null
            if(onSever != null)
            {
                //Dirty
                return onSever.ChildSectors.MinBy(i => (float)i.ClosestSurfaceDistance(position));
            }


            //Only one child sector, return first;
            if(ThisCluster.ChildSectors.Count == 1)
            {
                return ThisCluster.ChildSectors[0];
            }


            //Dirty
            return ThisCluster.ChildSectors.MinBy(i => (float)i.ClosestSurfaceDistance(position));
        }

        public static Vector3D GetNearestBorderDirection(Vector3D position, out SectorAPI nearestSector, out double borderDistance)
        {
            Vector3D sectorDir = Vector3D.Zero;
            double minSectorDistance = double.PositiveInfinity;
            nearestSector = null;

            foreach (SectorAPI sector in ThisCluster.ChildSectors)
            {
                Vector3D dir = sector.GetSurfaceDirection(position, out double distance);
                if(distance < minSectorDistance)
                {
                    sectorDir = dir;
                    minSectorDistance = distance;
                    nearestSector = sector;
                }
            }

            borderDistance = minSectorDistance;
            return sectorDir;
        }

        public static bool TryGetServer(byte ID, out ServerAPI found)
        {
            if(!serverAPIs.TryFind(x => x.ServerID == ID, out found))
                return false;

            return true;
        }

        public static bool IsInThisSyncGroup(ServerAPI server)
        {
            return server.SyncGroup == ThisServer.SyncGroup;
        }

        private static bool IsMessageForThisGroup(Msg msg)
        {
            byte senderGroup = TryGetServer(msg.fromServer, out ServerAPI sender) ? sender.SyncGroup : (byte)0;
            return SyncGroups.ShouldProcess(msg.PublishChannel, msg.fromServer, senderGroup, ThisServer.SyncGroup);
        }

        public static List<SectorAPI> GetChildSectors(SectorAPI CurrentSector)
        {
            List<SectorAPI> Children = new List<SectorAPI>();
            foreach (TreeNode<SectorAPI> Child in ThisCluster.SectorTree.FindTreeNode(x => x.Data.SectorID == CurrentSector.SectorID).Children)
            {
                Children.Add(Child.Data);
            }

            return Children;
        }




        private static String CreateIndent(int depth)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < depth; i++)
            {
                sb.Append("  ");
            }
            return sb.ToString();
        }
    }
}
