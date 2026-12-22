using NexusAPI.Messages;
using NexusAPI.Networking;
using NGPlugin.BoundarySystem;
using NGPlugin.BoundarySystem.Sectors;
using NGPlugin.Config;
using NGPlugin.Utilities;
using NLog;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.World;
using System;
using System.Linq;
using System.Text;
using Torch.Commands;
using Torch.Commands.Permissions;
using VRage.Game.ModAPI;
using VRageMath;
using NGPlugin.SyncComponents.Servers;

namespace NGPlugin.Commands
{
    public class LobbyCommands : CommandModule
    {
        [Command("lobby", "Sends you back to the lobby server")]
        [Permission(MyPromoteLevel.None)]
        public void GoToLobby()
        {
            if (Context.Player == null || Context.Player.SteamUserId == 0)
                return;


            if (RegionHandler.IsLobby)
            {
                Context.Respond("Youre already in the lobby idiot");
                return;
            }


            byte id = RegionHandler.ThisServer?.LobbyServerID ?? 0;
            if (id <= 0)
            {



                Context.Respond($"LobbyID : {RegionHandler.ThisServer.LobbyServerID}");

                Context.Respond("This Server Doesnt have a configured lobby. Check Controller Configs!");
                return;
            }




            //Check if lobby is online
            if (OnlineServerSync.onlineServers.Any(x => x.ServerId == id))
            {
                PlayerTransportSync.SendPlayerTo(Context.Player.SteamUserId, id, true, true);
                Context.Respond("Sending you to lobby! Do: [!nexus lobby cancel] to cancel your request");
            }
            else
            {
                Context.Respond($"Lobby (ID:{id}) is currently Offline!");
            }


        }
    }




    [Category("nexus")]
    public class IngameCommands : CommandModule
    {
        private static readonly Logger Log = LogManager.GetCurrentClassLogger();

        [Command("sectors", "Lists all sectors in the current world")]
        [Permission(MyPromoteLevel.None)]
        public void GetSectors(bool AddGps = false)
        {
            if (Context.Player == null || Context.Player.SteamUserId == 0)
                return;

            if (!RegionHandler.isSectored)
                return;


            StringBuilder SectorBuilder = new StringBuilder();
            foreach (var S in RegionHandler.ThisCluster.SectorTree)
            {


                string Display = string.Format("{0} - {1}", S.Data.SectorName, S.Data.SectorDescription);
                SectorBuilder.AppendLine(Display);


                if (AddGps)
                {
                    StringBuilder SectorGPSBuilder = new StringBuilder();

                    if(S.Parent != null)
                        SectorGPSBuilder.AppendLine($"Parent Sector: {S.Parent.Data.SectorName}");

                    string SubSectors = "Sub Sectors:";
                    foreach (var Sub in S.Children)
                        SubSectors += " " + Sub.Data.SectorName;

                    SectorGPSBuilder.AppendLine(SubSectors);
                    SectorGPSBuilder.AppendLine("");
                    SectorGPSBuilder.AppendLine("Description: " + S.Data.SectorDescription);

                    GameUtils.SendGps(S.Data.Center, S.Data.ToString(), SectorGPSBuilder.ToString(), Context.Player.IdentityId);
                }
            }

            Context.Respond(SectorBuilder.ToString());
        }

        [Command("getsectors", "obsolete command: use !nexus sectors")]
        [Permission(MyPromoteLevel.None)]
        public void CommandRedirect()
        {
            Context.Respond("This command is obsolete. Please use: !nexus sectors");
        } 

        [Command("lobby", "Sends you back to the lobby server")]
        [Permission(MyPromoteLevel.None)]
        public void GoToLobby()
        {
            if (Context.Player == null || Context.Player.SteamUserId == 0)
                return;


            if (RegionHandler.IsLobby)
            {
                Context.Respond("Youre already in the lobby idiot");
                return;
            }


            byte id = RegionHandler.ThisServer?.LobbyServerID ?? 0;
            if(id <= 0)
            {



                Context.Respond($"LobbyID : {RegionHandler.ThisServer.LobbyServerID}");

                Context.Respond("This Server Doesnt have a configured lobby. Check Controller Configs!");
                return;
            }


            

            //Check if lobby is online
            if (OnlineServerSync.onlineServers.Any(x => x.ServerId == id))
            {
                PlayerTransportSync.SendPlayerTo(Context.Player.SteamUserId, id, true, true);
                Context.Respond("Sending you to lobby! Do: [!nexus lobby cancel] to cancel your request"); 
            }
            else
            {
                Context.Respond($"Lobby (ID:{id}) is currently Offline!");
            }

            
        }

        [Command("nearestsector", "Gets the Nearest Sector")]
        [Permission(MyPromoteLevel.None)]
        public void GetNearestSector()
        {
            if (Context.Player == null || Context.Player.SteamUserId == 0)
                return;

            Vector3D playerPosition = Context.Player.GetPosition();
            Vector3D closestBorderDirection = RegionHandler.GetNearestBorderDirection(playerPosition, out SectorAPI nearest, out double borderDistance);
            string Name = $"Nearest Sector [{nearest.SectorName}]";

            GameUtils.SendGps(playerPosition + (closestBorderDirection * borderDistance), Name, "", Context.Player.IdentityId);
        }

        [Command("switch", "Admin switch to a sector: !nexus switch <clusterID> <sector ID or \"name\">. Leave out the sector to list them")]
        [Permission(MyPromoteLevel.Admin)]
        public void Switch(byte clusterID, string sector = "")
        {
            if (Context.Player == null || Context.Player.SteamUserId == 0)
                return;

            ClusterAPI cluster = RegionHandler.clusterAPIs.FirstOrDefault(x => x.ClusterID == clusterID);
            if (cluster == null)
            {
                string clusters = string.Join(", ", RegionHandler.clusterAPIs.Select(x => $"{x.ClusterID} - {x.ClusterName}"));
                Context.Respond($"Cluster {clusterID} not found! Clusters: {clusters}");
                return;
            }

            if (!cluster.TryFindSector(sector, out SectorAPI targetSector))
            {
                StringBuilder sb = new StringBuilder();
                if (!string.IsNullOrEmpty(sector))
                    sb.AppendLine($"Sector {sector} not found!");

                sb.AppendLine($"Sectors in {cluster.ClusterName}:");
                foreach (SectorAPI found in cluster.ChildSectors)
                    sb.AppendLine($"{found.SectorID} - {found.SectorName} [{found.ParentServer.Name}]");

                Context.Respond(sb.ToString());
                return;
            }

            ServerAPI targetServer = targetSector.ParentServer;
            ulong steamID = Context.Player.SteamUserId;
            if (!SyncBase.GetSync<OnlineServerSync>().TryJoin(targetServer.ServerID, steamID, out OnlineServerSync.FailedJoinMessage reason))
            {
                Context.Respond($"Cannot switch to {targetServer.Name}: {reason}");
                return;
            }

            // Characters carry their inventory, so they stay behind when switching to another sync group
            if (!RegionHandler.IsInThisSyncGroup(targetServer))
            {
                PlayerTransportSync.SendPlayerTo(steamID, targetServer.ServerID);
                Context.Respond($"Sending you to {targetServer.Name} without your character. Run the command again there to move to {targetSector.SectorName}.");
                return;
            }

            MyCharacter character = (MyCharacter)Context.Player.Character;
            if (character == null || character.IsDead || character.IsSitting)
            {
                Context.Respond("You must be standing in a character to switch!");
                return;
            }

            if (!cluster.TryGetOpenPosition(targetSector, out Vector3D position))
            {
                Context.Respond($"Could not find a position in {targetSector.SectorName} that is outside its sub sectors!");
                return;
            }

            if (targetServer.ServerID == RegionHandler.ThisServer.ServerID)
            {
                MatrixD worldMatrix = character.WorldMatrix;
                worldMatrix.Translation = position;
                character.Teleport(worldMatrix);
            }
            else
            {
                TransportSync.RequestCharacterTransfer(character, targetServer, position);
            }

            Context.Respond($"Switching to {targetSector.SectorName} on {targetServer.Name} at position {position}");
        }

        [Command("onlineservers", "Admin Switch Servers")]
        [Permission(MyPromoteLevel.None)]
        public void GetOnlineServer()
        {
            StringBuilder sb = new StringBuilder();
            foreach(var server in OnlineServerSync.onlineServers)
                sb.AppendLine($"{server.displayName} - [{server.ServerId}]");

            Context.Respond(sb.ToString());
 
        }

        [Command("refreshcharacter", "Refreshes Character and syncs control with server")]
        [Permission(MyPromoteLevel.None)]
        public void RefreshCharacter()
        {
            if (Context.Player?.Character == null)
                return;

            MyCharacter character = (MyCharacter)Context.Player.Character;
            MyPlayer player = Context.Player as MyPlayer;

            if (player == null)
                return;

            // Use the improved SpawnIntoCharacter which now properly handles online players
            // by calling TakeControl, which re-registers the character control on the server side
            GameUtils.SpawnIntoCharacter(player.Id, character);

            // Ensure character is standing
            character.Stand();

            Context.Respond("Refreshed Character - Server control re-synced");
        }


        [Command("info", "Gets Server/Sector Info")]
        [Permission(MyPromoteLevel.Admin)]
        public void Info()
        {
            if (Context.Player == null || Context.Player.SteamUserId == 0)
                return;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"ServerID: {RegionHandler.ThisServer.ServerID}");
            sb.AppendLine($"ServerName: {RegionHandler.ThisServer.Name}");
            sb.AppendLine($"LobbyID: {RegionHandler.ThisServer.LobbyServerID}");
            sb.AppendLine($"IsLobby: {RegionHandler.IsLobby}");
            sb.AppendLine($"IsSectored: {RegionHandler.isSectored}");
            sb.AppendLine($"SectorCount: {RegionHandler.ThisCluster.SectorTree.Count()}");
            sb.AppendLine($"GeneralSectorID: {RegionHandler.ThisCluster.GeneralSectorID}");
            Context.Respond(sb.ToString());
        }


    }


    [Category("d")]
    public class DiscordLinkCommands : CommandModule
    {
        private static Logger Log = LogManager.GetCurrentClassLogger();


        [Command("link", "Links your ingame steamID to the backend database. (Run discord command first)")]
        [Permission(MyPromoteLevel.None)]
        public async void dLink(int key)
        {
            if (Context.Player == null)
                return;

            DLinkMessage msg = new DLinkMessage();
            msg.steamID = Context.Player.SteamUserId;
            msg.passKey = key;
            msg.messageType = DLinkMessage.DLinkMessageType.dLink;

            string response = await msg.DirectSendToController(NexusAPI.Structures.DirectMsgType.DiscordLink, processReply);


            Context.Respond(response, VRageMath.Color.Yellow, "NexusLink");
        }

        private string processReply(Msg Received, bool success)
        {
            if (!success || !Received.GetMessage(out DLinkMessage msg))
            {
                return "Failed to send the command to the controller!";
            }

            if (string.IsNullOrEmpty(msg.response))
                msg.response = "Unknown error";
            return msg.response;
        }




        [Command("factionlink", "Links your faction's chat to discord")]
        [Permission(MyPromoteLevel.None)]
        public async void dFaction()
        {
            if (Context.Player == null)
                return;


            MyFaction fac = MySession.Static.Factions.GetPlayerFaction(Context.Player.IdentityId);
            if(fac == null)
            {
                Context.Respond("You must be in a faction to run this command!", VRageMath.Color.Yellow, "NexusLink");
                return;
            }

            if(fac.FounderId != Context.Player.IdentityId)
            {
                Context.Respond("You must be the faction founder to run this command!", VRageMath.Color.Yellow, "NexusLink");
                return;
            }



            DLinkMessage msg = new DLinkMessage();
            msg.steamID = Context.Player.SteamUserId;
            msg.messageType = DLinkMessage.DLinkMessageType.dFaction;
            msg.factionID = fac.FactionId;
            msg.factionTag = fac.Tag;


            string response = await msg.DirectSendToController(NexusAPI.Structures.DirectMsgType.DiscordLink, processReply);

            Context.Respond(response);
        }





    }
}
