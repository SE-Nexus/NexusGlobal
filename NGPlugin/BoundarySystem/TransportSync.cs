using HarmonyLib;
using NexusAPI.Messages;
using NexusAPI.Networking;
using NexusAPI.Structures;
using NexusAPI.Utilities;
using NGPlugin.BoundarySystem.Sectors;
using NGPlugin.Config;
using NGPlugin.Utilities;
using NLog;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.Entities.Character.Components;
using Sandbox.Game.Multiplayer;
using Sandbox.Game.World;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows.Media;
using Torch.Managers.PatchManager;
using VRageMath;
using NGPlugin.SyncComponents.Servers;

namespace NGPlugin.BoundarySystem
{
    public class TransportSync : SyncBase
    {
        private static readonly Logger Log = LogManager.GetCurrentClassLogger();
        private static MethodInfo OnSetPlayerDeadSuccess;
        const string font = "White";
        const int HudTimerInterval = 1000;

        public static List<GridDeletion> queuedGridDeletions = new List<GridDeletion>();
        public static List<CharacterDeletion> queuedCharacterDeletions = new List<CharacterDeletion>();


        public TransportSync() { }


        public override void Loaded()
        {
            NetSubscriber.TrySubscribe(MessageType.GridTransport, onGridReceived);
            NetSubscriber.TrySubscribe(MessageType.CharacterTransport, onCharacterReceived);
        }

        public override void Update60()
        {
            for (int i = queuedGridDeletions.Count - 1; i >= 0; i--)
            {
                //Loop through grid to delete
                if (queuedGridDeletions[i].canDelete())
                {
                    queuedGridDeletions[i].delete();
                    queuedGridDeletions.RemoveAt(i);
                }
            }


            for (int i = queuedCharacterDeletions.Count - 1; i >= 0; i--)
            {
                //Loop through grid to delete
                if (queuedCharacterDeletions[i].canDelete())
                {
                    queuedCharacterDeletions[i].delete();
                    queuedCharacterDeletions.RemoveAt(i);
                }
            }


        }

        public override void Stop()
        {
            foreach (var grid in queuedGridDeletions)
                grid.delete();
        }

        public override void Patch(PatchManager patcher)
        {
            OnSetPlayerDeadSuccess = AccessTools.Method(typeof(MyPlayerCollection), "OnSetPlayerDeadSuccess");
            base.Patch(patcher);
        }

        private async void onGridReceived(Msg Received)
        {



            if (!Received.GetMessage(out GridTransportMessage msg))
                return;

            /* Spawn Grid */
            log.Info($"Received Grid! Attempting to Spawn...", Brushes.Coral);
            await msg.trySpawn();
        }


        private void onCharacterReceived(Msg Received)
        {
            if (!Received.GetMessage(out CharacterTransportMessage msg))
                return;

            /* Spawn character */
            msg.TrySpawn();
        }



        public static void RequestGridTransfer(List<MyCubeGrid> gridGroups, MyCubeGrid biggestGrid, ServerAPI server, Vector3D Position, bool NPCGrid = false, bool SpawnInOriginalPos = true)
        {

            if (queuedGridDeletions.Any(x => x.BiggestGridID == biggestGrid.EntityId))
                return;

            if (!RegionHandler.IsInThisSyncGroup(server))
            {
                Log.Warn($"Refused to send grid {biggestGrid.DisplayName} to server {server.ServerID}: it is in another sync group");
                return;
            }

            GridTransportMessage transport = new GridTransportMessage(server, Position, NPCGrid, 1, SpawnInOriginalPos);

            //If we dont need to transfer, we can just teleport the grid over deletein it
            if (!transport.StartTransfer(gridGroups, biggestGrid))
                return;

            List<PlayerDef> players = transport.playerLocations;
            if (players.Count == 0)
            {
                gridGroups.CloseAllGrids();


            }
            else
            {
                // Close all seated pilots locally to prevent duplicate CharacterTransportMessages
                // The pilots will be recreated on the destination server from the grid's ObjectBuilder
                CloseSeatedPilots(gridGroups);

                GridDeletion deletion = new GridDeletion(biggestGrid.EntityId, players, gridGroups);
                queuedGridDeletions.Add(deletion);
            }

        }

        public static void RequestGateTransfer(List<MyCubeGrid> gridGroups, MyCubeGrid biggestGrid, ServerAPI server, Vector3D Position, GateAPI inboundGate, bool NPCGrid = false)
        {
            if (queuedGridDeletions.Any(x => x.BiggestGridID == biggestGrid.EntityId))
                return;

            if (!RegionHandler.IsInThisSyncGroup(server))
            {
                Log.Warn($"Refused to send grid {biggestGrid.DisplayName} to server {server.ServerID}: it is in another sync group");
                return;
            }

            GridTransportMessage transport = new GridTransportMessage(server, Position, NPCGrid, 2, false);
            transport.SetGateData(inboundGate);

            //If we dont need to transfer, we can just teleport the grid over deletein it
            if (!transport.StartTransfer(gridGroups, biggestGrid))
                return;


            List<PlayerDef> players = transport.playerLocations;
            if (players.Count == 0)
            {
                gridGroups.CloseAllGrids();
            }
            else
            {
                // Close all seated pilots locally to prevent duplicate CharacterTransportMessages
                // The pilots will be recreated on the destination server from the grid's ObjectBuilder
                CloseSeatedPilots(gridGroups);

                GridDeletion deletion = new GridDeletion(biggestGrid.EntityId, players, gridGroups);
                queuedGridDeletions.Add(deletion);
            }
        }



        public static void RequestCharacterTransfer(MyCharacter ExistingCharacter, ServerAPI server, Vector3D? Force = null)
        {
            if (queuedCharacterDeletions.Any(x => x.BiggestGridID == ExistingCharacter.EntityId))
                return;


            MyIdentity PlayerIdentity = ExistingCharacter.GetIdentity();
            MyPlayer.PlayerId PlayerID = ExistingCharacter.GetClientIdentity();

            if (PlayerIdentity == null || PlayerID == null || !PlayerID.IsValid)
            {
                ExistingCharacter.Close();
                return;
            }




            CharacterTransportMessage.SendCharacterToServer(ExistingCharacter, server, Force);
            CharacterDeletion deletion = new CharacterDeletion(ExistingCharacter.EntityId, ExistingCharacter);
            queuedCharacterDeletions.Add(deletion);



        }










        #region CharacterSpawning

        /// <summary>
        /// Closes all seated pilots in the given grids to prevent duplicate CharacterTransportMessages
        /// when grids are transferred between servers. The pilots are already serialized into the
        /// grid's ObjectBuilder and will be recreated on the destination server.
        /// </summary>
        private static void CloseSeatedPilots(List<MyCubeGrid> gridGroups)
        {
            foreach (MyCubeGrid grid in gridGroups)
            {
                foreach (MyCockpit cockpit in grid.GetFatBlocks<MyCockpit>())
                {
                    if (cockpit?.Pilot == null)
                        continue;

                    MyCharacter pilot = cockpit.Pilot;
                    Log.Info($"Closing seated pilot {pilot.DisplayName} before grid transfer");
                    pilot.Close();
                }
            }
        }

        public static void SpawnCharacterNextToGrid(PlayerItem Player, MyCubeGrid Grid)
        {
            try
            {

                if (!Player.TryGetPlayerIdentity(out MyIdentity Identity))
                {
                    Log.Fatal("Unable to get player identity for user: " + Player.SteamID + ". Could be desync?");
                    return;
                }

                try
                {
                    Player.SetRelativeVelocity(Grid);
                    if (!Player.TrySpawnCharacter(out MyCharacter Character))
                        return;

                    Character.Components.Get<MyCharacterJetpackComponent>()?.TurnOnJetpack(true);
                }
                catch (Exception ex)
                {
                    Log.Error(ex);
                }

            }
            catch (Exception ex)
            {
                Log.Error(ex);
            }



        }

        #endregion

        #region HudDisplay 




        public static void displayHud(MyPlayer player)
        {

            Vector3D currentPOS = player.GetPosition();
            /* Compute linear scale for warning distance based off of speed */


            Vector3 velocity = Vector3.Zero;
            player.Controller.ControlledEntity.GetLinearVelocity(ref velocity);
            float lenghthy = velocity.Length();
            double warnDistance = 1500 + (lenghthy * 25);



            //If we are super far away then we need 
            if (!GetDistanceToNearestBoundary(velocity, currentPOS, out double Distance, out SectorAPI Sector, warnDistance))
                return;







            //You are not in a sector
            if (Sector != null)
            {
                SectorAPI targetSector = Sector;




                OnlineServerSync onlineSync = SyncBase.GetSync<OnlineServerSync>();
                if (!onlineSync.TryJoin(targetSector.OnServerID, player.Id.SteamId, out OnlineServerSync.FailedJoinMessage Reason))
                {

                    string ErrorWarning;
                    switch (Reason)
                    {
                        case OnlineServerSync.FailedJoinMessage.ServerIsFull:
                            ErrorWarning = $"*WARNING* \n {targetSector.ParentServer.Name} is currently FULL! You are being pushed back to an online sector!";
                            break;

                        case OnlineServerSync.FailedJoinMessage.Whitelisted:
                            ErrorWarning = $"*WARNING* \n {targetSector.ParentServer.Name} is WHITELISTED! You are being pushed back to an online sector!";
                            break;

                        case OnlineServerSync.FailedJoinMessage.ServerOffline:
                            ErrorWarning = $"*WARNING* \n Approaching {targetSector.ParentServer.Name} is Offline/Restarting! You are being pushed back to an online sector!!";
                            break;

                        default:
                            ErrorWarning = $"*WARNING* \n Unable to provide reason for failed to join server!";
                            break;
                    }


                    MyVisualScriptLogicProvider.ShowNotification(ErrorWarning, EntityScanner.HudTimerInterval - 25, font, player.Identity.IdentityId);
                    return;
                }


            }
            else
            {
                //If we are nearing sector border but we dont have a target sector, they are leaving
                string Warning = string.Format("You are nearing the void! {1}m!", Math.Round(Distance, 2));
                MyVisualScriptLogicProvider.ShowNotification(Warning, EntityScanner.HudTimerInterval - 25, font, player.Identity.IdentityId);
            }

        }




        private static bool GetDistanceToNearestBoundary(Vector3 Velocity, Vector3D Position, out double RemainingDistance, out SectorAPI Sector, double warnDistance = 1500)
        {
            //Lets first get Sector

            Sector = null;
            RemainingDistance = 0;

            //Get my smallest sector im inside
            if (RegionHandler.TryGetSmallestSector(Position, out TreeNode<SectorAPI> smallestNode))
            {
                SectorAPI CurrentSector = smallestNode.Data;

                //IF we are inside current sector, get distance and return the parent. (We are leaving this sector)
                RemainingDistance = CurrentSector.ClosestSurfaceDistance(Position);

                //Check to see if we even need to warn
                if (RemainingDistance > warnDistance || Velocity.LengthSquared() <= .1)
                    return false;
            }
            else
            {
                Log.Warn($"Position {Position} is not valid sector regions! Please check sector setup");
                return false;
            }


            //Compute Future position
            Vector3D FuturePos = ((Vector3D)Velocity.Normalized() * (2 * RemainingDistance)) + Position;

            if (smallestNode.Parent == null || !RegionHandler.TryGetSmallestSector(FuturePos, out TreeNode<SectorAPI> smallestFutureNode, smallestNode.Parent ?? null))
            {
                //Not approaching a valid sector (Need to warn player)
                Log.Warn("Not approaching a valid sector! (General sector has fixed limit)");
                return false;
            }



            Sector = smallestFutureNode.Data;
            return smallestFutureNode != smallestNode;
        }


        public class GridDeletion
        {
            public const byte timeLimit = 10;
            public byte timeCount = 0;
            public long BiggestGridID;
            public List<PlayerDef> pendingPlayers = new List<PlayerDef>();
            public List<MyCubeGrid> gridGroups;

            public GridDeletion(long biggestGrid, List<PlayerDef> defs, List<MyCubeGrid> gridGroups)
            {
                this.pendingPlayers = defs;
                this.BiggestGridID = biggestGrid;
                this.gridGroups = gridGroups;
            }


            public bool canDelete()
            {

                bool success = true;
                foreach (PlayerDef def in pendingPlayers)
                {
                    if (MySession.Static.Players.IsPlayerOnline(def.IdentityID))
                    {
                        success = false;
                        break;
                    }
                }

                timeCount++;
                if (timeCount > 10)
                {
                    success = true;
                }

                return success;
            }

            public void delete()
            {
                foreach (PlayerDef def in pendingPlayers)
                {
                    //Delete character if they are still online for some reason
                    MyIdentity id = MySession.Static.Players.TryGetIdentity(def.IdentityID);

                    if (id != null)
                    {
                        id.Character?.Close();
                        Log.Info("Deleted lingering character");
                    }
                        

                }

                gridGroups.CloseAllGrids();
            }
        }

        public class CharacterDeletion
        {
            public const byte timeLimit = 10;
            public byte timeCount = 0;
            public long BiggestGridID;
            public MyCharacter character;

            public CharacterDeletion(long characterID, MyCharacter character)
            {
                this.BiggestGridID = characterID;
                this.character = character;
            }


            public bool canDelete()
            {
                bool success = true;

                if (character.MarkedForClose)
                    return true;

                if (!character.GetPlayerId(out var playerId))
                    return true;

                if (MySession.Static.Players.IsPlayerOnline(ref playerId))
                    return false;

                timeCount++;
                if (timeCount > 10)
                {
                    success = true;
                }

                return success;
            }

            public void delete()
            {
                character.Close();
            }
        }


        #endregion

    }
}
