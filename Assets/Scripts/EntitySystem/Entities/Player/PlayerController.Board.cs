using System;
using Unity.Mathematics;
using Unity.Netcode;
using UnityEngine;

using TheRavine.Base;

namespace TheRavine.EntityControl
{
    // The boards of the colonies: the server tells the owner where the boards in its sight stand and, while the window is open, what the board
    // of its own colony shows.
    public partial class PlayerController
    {
        [SerializeField] private float boardReach = 6f, boardSight = 120f, boardViewSeconds = 0.5f, boardPlacesSeconds = 1f;
        private BoardPlace[] boardPlaces = new BoardPlace[ColonyBoard.MaxPlaces];
        private BoardPlace[] boardFresh = new BoardPlace[ColonyBoard.MaxPlaces];
        private int boardPlaceCount;
        private double nextBoardPlaces;
        private bool boardWatched;
        private byte[] sentBoard;
        private double nextBoardView;

        internal float BoardReach => boardReach;
        internal ReadOnlySpan<BoardPlace> BoardPlaces => new(boardPlaces, 0, boardPlaceCount);

        public bool RequestBoardWatch(bool open)
        {
            if (!IsSpawned || !IsOwner) return false;
            BoardWatchServerRpc(open);
            return true;
        }

        [ServerRpc]
        private void BoardWatchServerRpc(bool open)
        {
            if (open && (!ProfileAuthorityReady || !TryConsumeMarket())) return;
            boardWatched = open;
            sentBoard = null;
            nextBoardView = 0d;
        }

        private void PublishBoards()
        {
            double now = Time.unscaledTimeAsDouble;
            if (now >= nextBoardPlaces)
            {
                nextBoardPlaces = now + boardPlacesSeconds;
                PublishBoardPlaces();
            }
            if (!boardWatched || now < nextBoardView) return;
            nextBoardView = now + boardViewSeconds;

            Vector3 self = transform.position;
            var at = new float2(self.x, self.z);
            PlayerBody body = playerEntity is PlayerEntity player && !player.IsDisposed && player.IsActive.Value ? player.Body : null;
            BoardState state = body == null || !body.HasVitals ? BoardState.NotReady : ColonyBoard.Check(body.Colony, !body.IsDead, at, boardReach);
            byte[] data = ColonyBoardPacket.Build(body?.Colony, state, at, SimulationClock.TimeD, in SimulationRules.Frame).Encode();
            if (sentBoard != null && data.AsSpan().SequenceEqual(sentBoard)) return;
            sentBoard = data;
            ColonyBoardClientRpc(data, OwnerTarget());
        }

        private void PublishBoardPlaces()
        {
            Vector3 self = transform.position;
            int count = ServiceLocator.Services.TryGet(out ColonyRegistry colonies)
                ? ColonyBoard.CollectPlaces(colonies, new float2(self.x, self.z), boardSight, boardFresh)
                : 0;
            if (count == boardPlaceCount && boardFresh.AsSpan(0, count).SequenceEqual(boardPlaces.AsSpan(0, count))) return;

            (boardPlaces, boardFresh) = (boardFresh, boardPlaces);
            boardPlaceCount = count;
            if (!IsOwner) BoardPlacesClientRpc(ColonyBoard.EncodePlaces(BoardPlaces), OwnerTarget());
        }

        [ClientRpc]
        private void BoardPlacesClientRpc(byte[] data, ClientRpcParams rpcParams = default)
        {
            if (!IsOwner || IsServer || !ColonyBoard.TryDecodePlaces(data, boardFresh, out int count)) return;
            (boardPlaces, boardFresh) = (boardFresh, boardPlaces);
            boardPlaceCount = count;
        }

        [ClientRpc]
        private void ColonyBoardClientRpc(byte[] data, ClientRpcParams rpcParams = default)
        {
            if (IsOwner && ColonyBoardPacket.TryDecode(data, out ColonyBoardPacket packet))
                entityEventBus?.Invoke(playerEntity, new ColonyBoardEvent { Packet = packet });
        }
    }
}
