using System.Net;
using System.Net.Sockets;

namespace OpenRA.iOS;

public static class IosLanImportNetwork
{
	public static IPAddress? Select(IEnumerable<(string Name, bool Up, IPAddress Address)> candidates) =>
		candidates.Where(c => c.Up && (c.Name == "en0" || c.Name == "bridge100") &&
			c.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(c.Address) &&
			c.Address.GetAddressBytes()[0] is > 0 and < 224 &&
			!(c.Address.GetAddressBytes()[0] == 169 && c.Address.GetAddressBytes()[1] == 254))
			.OrderBy(c => c.Name == "bridge100" ? 0 : 1)
			.Select(c => c.Address).FirstOrDefault();
}
