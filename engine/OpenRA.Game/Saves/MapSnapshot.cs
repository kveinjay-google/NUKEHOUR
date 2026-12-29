using System.IO;
using OpenRA.Saves;

namespace OpenRA
{
	public sealed partial class Map
	{
		internal GameSaveSnapshotMapState CaptureSnapshotState() => new GameSaveSnapshotMapState
		{
			Bounds = Bounds,
			ProjectedTopLeft = ProjectedTopLeft,
			ProjectedBottomRight = ProjectedBottomRight,
			ProjectedCells = ProjectedCells,
			AllCells = AllCells,
			AllEdgeCells = AllEdgeCells,
			Tiles = Tiles,
			Resources = Resources,
			Height = Height,
			Ramp = Ramp,
			CustomTerrain = CustomTerrain,
			CachedTerrainIndexes = cachedTerrainIndexes,
			InitializedCellProjection = initializedCellProjection,
			CellProjection = cellProjection,
			InverseCellProjection = inverseCellProjection,
			ProjectedHeight = projectedHeight,
			ProjectionSafeBounds = projectionSafeBounds,
			CellProjectionChanged = CellProjectionChanged
		};

		internal void ValidateSnapshotState(GameSaveSnapshotMapState state)
		{
			if (state == null)
				throw new InvalidDataException("The snapshot has no mutable map state.");
			if (state.Bounds.Width <= 0 || state.Bounds.Height <= 0 || state.ProjectedCells == null ||
				state.AllCells == null || state.AllEdgeCells == null)
				throw new InvalidDataException("The snapshot has incomplete map bounds.");
			ValidateSnapshotLayer(state.Tiles);
			ValidateSnapshotLayer(state.Resources);
			ValidateSnapshotLayer(state.Height);
			ValidateSnapshotLayer(state.Ramp);
			ValidateSnapshotLayer(state.CustomTerrain);
			if (state.CachedTerrainIndexes != null)
				ValidateSnapshotLayer(state.CachedTerrainIndexes);
			if (state.InitializedCellProjection)
			{
				ValidateSnapshotLayer(state.CellProjection);
				ValidateSnapshotLayer(state.InverseCellProjection);
				ValidateSnapshotLayer(state.ProjectedHeight);
			}
		}

		void ValidateSnapshotLayer<T>(CellLayer<T> layer)
		{
			if (layer == null || layer.GridType != Grid.Type || layer.Size.Width != MapSize.X || layer.Size.Height != MapSize.Y)
				throw new InvalidDataException("A snapshot map layer has incompatible dimensions.");
		}

		internal void RestoreSnapshotState(GameSaveSnapshotMapState state)
		{
			Bounds = state.Bounds;
			ProjectedTopLeft = state.ProjectedTopLeft;
			ProjectedBottomRight = state.ProjectedBottomRight;
			ProjectedCells = state.ProjectedCells;
			AllCells = state.AllCells;
			AllEdgeCells = state.AllEdgeCells;
			Tiles = state.Tiles;
			Resources = state.Resources;
			Height = state.Height;
			Ramp = state.Ramp;
			CustomTerrain = state.CustomTerrain;
			cachedTerrainIndexes = state.CachedTerrainIndexes;
			initializedCellProjection = state.InitializedCellProjection;
			cellProjection = state.CellProjection;
			inverseCellProjection = state.InverseCellProjection;
			projectedHeight = state.ProjectedHeight;
			projectionSafeBounds = state.ProjectionSafeBounds;
			CellProjectionChanged = state.CellProjectionChanged;
		}
	}
}
