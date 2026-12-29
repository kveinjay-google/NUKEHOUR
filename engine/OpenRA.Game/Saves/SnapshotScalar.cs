using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace OpenRA.Saves
{
	internal static class SnapshotScalar
	{
		static readonly Dictionary<Type, string> Ids = new Dictionary<Type, string>
		{
			[typeof(bool)] = "bool", [typeof(byte)] = "u8", [typeof(sbyte)] = "i8", [typeof(short)] = "i16", [typeof(ushort)] = "u16",
			[typeof(int)] = "i32", [typeof(uint)] = "u32", [typeof(long)] = "i64", [typeof(ulong)] = "u64", [typeof(char)] = "char",
			[typeof(float)] = "f32", [typeof(double)] = "f64", [typeof(decimal)] = "decimal", [typeof(string)] = "string"
		};

		public static bool IsScalar(Type type) => Ids.ContainsKey(type);
		public static string Id(Type type) => Ids[type];

		public static string Encode(object value)
		{
			switch (value)
			{
				case bool boolean: return boolean ? "true" : "false";
				case float single: return unchecked((uint)BitConverter.SingleToInt32Bits(single)).ToString("x8", CultureInfo.InvariantCulture);
				case double number: return unchecked((ulong)BitConverter.DoubleToInt64Bits(number)).ToString("x16", CultureInfo.InvariantCulture);
				case decimal number:
					var bits = decimal.GetBits(number);
					return string.Concat(Array.ConvertAll(bits, part => unchecked((uint)part).ToString("x8", CultureInfo.InvariantCulture)));
				case char character: return ((ushort)character).ToString(CultureInfo.InvariantCulture);
				default: return Convert.ToString(value, CultureInfo.InvariantCulture);
			}
		}

		public static object Decode(string id, string value)
		{
			var style = NumberStyles.AllowLeadingSign;
			var culture = CultureInfo.InvariantCulture;
			try
			{
				switch (id)
				{
					case "bool": return value == "true" ? true : value == "false" ? false : throw new FormatException();
					case "u8": return byte.Parse(value, style, culture);
					case "i8": return sbyte.Parse(value, style, culture);
					case "i16": return short.Parse(value, style, culture);
					case "u16": return ushort.Parse(value, style, culture);
					case "i32": return int.Parse(value, style, culture);
					case "u32": return uint.Parse(value, style, culture);
					case "i64": return long.Parse(value, style, culture);
					case "u64": return ulong.Parse(value, style, culture);
					case "char": return (char)ushort.Parse(value, style, culture);
					case "f32":
						if (value.Length != 8) throw new FormatException();
						return BitConverter.Int32BitsToSingle(unchecked((int)uint.Parse(value, NumberStyles.AllowHexSpecifier, culture)));
					case "f64":
						if (value.Length != 16) throw new FormatException();
						return BitConverter.Int64BitsToDouble(unchecked((long)ulong.Parse(value, NumberStyles.AllowHexSpecifier, culture)));
					case "decimal":
						if (value.Length != 32) throw new FormatException();
						var bits = new int[4];
						for (var i = 0; i < bits.Length; i++)
							bits[i] = unchecked((int)uint.Parse(value.Substring(i * 8, 8), NumberStyles.AllowHexSpecifier, culture));
						return new decimal(bits);
					default: throw new InvalidDataException("Unknown snapshot scalar ID.");
				}
			}
			catch (Exception exception) when (exception is FormatException || exception is OverflowException || exception is ArgumentException)
			{
				throw new InvalidDataException("Invalid snapshot scalar.", exception);
			}
		}
	}
}
