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

        [Command("switch", "Admin Switch Servers")]
        [Permission(MyPromoteLevel.Admin)]
        public void Switch(byte serverID)
        {
            if (Context.Player == null || Context.Player.SteamUserId == 0)
                return;

            MyCharacter character = (MyCharacter)Context.Player.Character;
            if (character == null)
            {
                Context.Respond("You must have a character to switch servers!");
                return;
            }

            // Get target server
            if (!RegionHandler.TryGetServer(serverID, out ServerAPI targetServer))
            {
                Context.Respond($"Server {serverID} not found!");
                return;
            }

            // Switching works by moving into the target's sector, and each cluster only has its own sectors
            if (RegionHandler.isSectored && targetServer.OnClusterID != RegionHandler.ThisServer.OnClusterID)
            {
                Context.Respond($"{targetServer.Name} is not in this cluster! Use the lobby to get there.");
                return;
            }

            // Get a safe spawn position in a sector on the target server
            Vector3D spawnPosition = GetSafeSpawnPositionOnServer(targetServer, out string positionError);

            if (spawnPosition == Vector3D.Zero && !string.IsNullOrEmpty(positionError))
            {
                Context.Respond($"Could not find a safe spawn location on server {serverID}: {positionError}");
                return;
            }

            // Teleport the player to the safe position on the target server
            MatrixD worldMatrix = character.WorldMatrix;
            worldMatrix.Translation = spawnPosition;
            character.Teleport(worldMatrix);

            Context.Respond($"Teleported to server {targetServer.Name} [{serverID}] at position {spawnPosition}");
        }

        /// <summary>
        /// Gets a safe spawn position within a sector on the target server.
        /// Ensures the position is actually within the target sector and not overlapping into another server's sector.
        /// </summary>
        private Vector3D GetSafeSpawnPositionOnServer(ServerAPI targetServer, out string errorMessage)
        {
            errorMessage = "";

            if (targetServer?.ChildSectors == null || targetServer.ChildSectors.Count == 0)
            {
                errorMessage = "Server has no sectors";
                Log.Warn($"[Switch] {errorMessage} for server {targetServer?.Name}");
                return Vector3D.Zero;
            }

            Log.Info($"[Switch] Attempting to find spawn position in {targetServer.ChildSectors.Count} sectors on server {targetServer.Name}");

            // Try each child sector to find a valid spawn position
            foreach (SectorAPI targetSector in targetServer.ChildSectors)
            {
                try
                {
                    // Get the max bounding sphere inside the sector as a safe spawn point
                    BoundingSphereD boundingSphere = targetSector.GetMaxBoundingSphereInside();
                    Vector3D candidatePosition = boundingSphere.Center;

                    Log.Debug($"[Switch] Sector {targetSector.SectorName}: BoundingSphere Center={candidatePosition}, Radius={boundingSphere.Radius}");

                    // Verify the position is actually in the target sector
                    if (targetSector.Contains(candidatePosition))
                    {
                        Log.Info($"[Switch] Found valid spawn position in sector {targetSector.SectorName} at {candidatePosition}");
                        return candidatePosition;
                    }

                    // If center fails, try moving inward from the surface
                    Vector3D surfaceDir = targetSector.GetSurfaceDirection(candidatePosition, out double distance);
                    Log.Debug($"[Switch] Center check failed. Surface distance: {distance}, direction: {surfaceDir}");

                    if (distance > 1)
                    {
                        // Move 50% of the way inward from the surface
                        candidatePosition = candidatePosition - (surfaceDir * (distance * 0.5));

                        if (targetSector.Contains(candidatePosition))
                        {
                            Log.Info($"[Switch] Found valid spawn position (50% inward) in sector {targetSector.SectorName} at {candidatePosition}");
                            return candidatePosition;
                        }
                    }

                    // Try moving more aggressively inward
                    candidatePosition = boundingSphere.Center - (surfaceDir * Math.Min(distance * 0.1, 100));
                    if (targetSector.Contains(candidatePosition))
                    {
                        Log.Info($"[Switch] Found valid spawn position (10% inward) in sector {targetSector.SectorName} at {candidatePosition}");
                        return candidatePosition;
                    }

                    Log.Debug($"[Switch] Failed to find valid position in sector {targetSector.SectorName}");
                }
                catch (Exception ex)
                {
                    Log.Error($"[Switch] Error checking sector {targetSector.SectorName}: {ex.Message}");
                }
            }

            errorMessage = $"No valid spawn position found in any of the {targetServer.ChildSectors.Count} sectors";
            Log.Warn($"[Switch] {errorMessage}");
            return Vector3D.Zero;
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
