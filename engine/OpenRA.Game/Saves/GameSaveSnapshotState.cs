using System;
using System.Collections.Generic;
using OpenRA.Effects;
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Support;
using OpenRA.Traits;

namespace OpenRA.Saves
{
	public interface IGameSaveSnapshotProvider
	{
		byte[] Capture(World world);
		GameSaveSnapshotState Restore(World world, byte[] payload);
		void CompletePresentation(World world, WorldRenderer renderer);
		void HandleRestoreFailure(World world);
	}

	// Opt in only if every successful Capture returns a new, exclusively owned
	// array. The provider must never retain, reuse or mutate it after return.
	public interface ITransfersSnapshotGraph : IGameSaveSnapshotProvider { }

	// These roots are the durable boundary of a match. The schema registry supplies
	// the actor, trait, activity and effect contracts reachable from them.
	public sealed class GameSaveSnapshotState
	{
		public string MapUid;
		public int Timestep;
		public int WorldTick;
		public int SyncHash;
		public uint NextActorId;
		public bool Paused;
		public bool PredictedPaused;
		public bool IsGameOver;
		public int ReplayTimestep;
		public SortedDictionary<uint, Actor> Actors;
		public GameSaveSnapshotActor[] ActorTraits;
		public List<IEffect> Effects;
		public List<IEffect> UnpartitionedEffects;
		public List<ISync> SyncedEffects;
		public Player[] Players;
		public Actor WorldActor;
		public Player LocalPlayer;
		public Player RenderPlayer;
		public MersenneTwister SharedRandom;
		public MersenneTwister LocalRandom;
		public LongBitSet<PlayerBitMask> AllPlayersMask;
		public GameInformation GameInformation;
		public ISelection Selection;
		public IControlGroups ControlGroups;
		public Action<Actor> ActorAdded;
		public Action<Actor> ActorRemoved;
		public GameSaveSnapshotMapState Map;
	}

	public sealed class GameSaveSnapshotActor
	{
		public Actor Actor;
		public object[] Traits;
	}

	public sealed class GameSaveSnapshotMapState
	{
		public Rectangle Bounds;
		public WPos ProjectedTopLeft;
		public WPos ProjectedBottomRight;
		public PPos[] ProjectedCells;
		public CellRegion AllCells;
		public List<CPos> AllEdgeCells;
		public CellLayer<TerrainTile> Tiles;
		public CellLayer<ResourceTile> Resources;
		public CellLayer<byte> Height;
		public CellLayer<byte> Ramp;
		public CellLayer<byte> CustomTerrain;
		public CellLayer<short> CachedTerrainIndexes;
		public bool InitializedCellProjection;
		public CellLayer<PPos[]> CellProjection;
		public CellLayer<List<MPos>> InverseCellProjection;
		public CellLayer<byte> ProjectedHeight;
		public Rectangle ProjectionSafeBounds;
		public Action<CPos> CellProjectionChanged;
	}
}
