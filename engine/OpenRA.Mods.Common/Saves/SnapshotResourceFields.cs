using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace OpenRA.Mods.Common.Saves
{
	// Linked into the packaged-assembly audit so resource paths use one field policy.
	public static class SnapshotResourceFields
	{
		public static FieldInfo[] GetFields(Type type)
		{
			var fields = new List<FieldInfo>();
			for (var current = type; current != null && current != typeof(object); current = current.BaseType)
				fields.AddRange(current.GetFields(BindingFlags.Instance | BindingFlags.Public |
					BindingFlags.NonPublic | BindingFlags.DeclaredOnly));
			// These new scalar rule switches cannot own resource identities. Excluding
			// them preserves all published binding paths while rules reload their values.
			return fields.Where(field =>
					!(field.DeclaringType.FullName == "OpenRA.Mods.Common.Traits.ArmamentInfo" &&
						field.Name == "ForceFireOnly" && field.FieldType == typeof(bool?)) &&
					!(field.DeclaringType.FullName == "OpenRA.Mods.Common.Traits.LocomotorInfo" &&
						field.Name == "UseMapTerrainBounds" && field.FieldType == typeof(bool)) &&
					!field.FieldType.IsPointer && !field.FieldType.IsByRefLike &&
					(field.DeclaringType.FullName != "OpenRA.Mods.Common.Traits.MobileInfo" ||
						field.Name != "locomotor" && field.Name != "locomotorWorldActor"))
				.OrderBy(field => field.DeclaringType.FullName, StringComparer.Ordinal)
				.ThenBy(field => field.Name, StringComparer.Ordinal).ToArray();
		}
	}
}
