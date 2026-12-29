using System.Text.Json;
using Foundation;
using OpenRA.Network;
using Security;

namespace OpenRA.iOS;

sealed class IosRankedCredentialStore : IRankedCredentialStore
{
	const string Service = "com.nukehour.ranked";
	const string Account = "session-v1";
	static readonly JsonSerializerOptions JsonOptions = new()
	{
		PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
		PropertyNameCaseInsensitive = true,
	};

	public bool IsAvailable => true;

	static SecRecord Query() => new(SecKind.GenericPassword)
	{
		Service = Service,
		Account = Account,
	};

	public RankedStoredCredential? Load()
	{
		using var query = Query();
		using var result = SecKeyChain.QueryAsRecord(query, out var status);
		if (status == SecStatusCode.ItemNotFound)
			return null;
		if (status != SecStatusCode.Success || result?.ValueData == null)
			throw new InvalidOperationException($"iOS Keychain read failed with status {status}.");

		var bytes = result.ValueData.ToArray();
		if (bytes.Length is < 1 or > 4096)
			throw new InvalidOperationException("Stored ranked credential had an invalid size.");
		return JsonSerializer.Deserialize<RankedStoredCredential>(bytes, JsonOptions) ??
			throw new InvalidOperationException("Stored ranked credential was invalid.");
	}

	public void Save(RankedStoredCredential credential)
	{
		ArgumentNullException.ThrowIfNull(credential);
		var bytes = JsonSerializer.SerializeToUtf8Bytes(credential, JsonOptions);
		if (bytes.Length > 4096)
			throw new InvalidOperationException("Ranked credential exceeded the Keychain size policy.");

		Delete();
		using var record = Query();
		record.Accessible = SecAccessible.AfterFirstUnlockThisDeviceOnly;
		record.ValueData = NSData.FromArray(bytes);
		var status = SecKeyChain.Add(record);
		if (status != SecStatusCode.Success)
			throw new InvalidOperationException($"iOS Keychain write failed with status {status}.");
	}

	public void Delete()
	{
		using var query = Query();
		var status = SecKeyChain.Remove(query);
		if (status != SecStatusCode.Success && status != SecStatusCode.ItemNotFound)
			throw new InvalidOperationException($"iOS Keychain delete failed with status {status}.");
	}
}
