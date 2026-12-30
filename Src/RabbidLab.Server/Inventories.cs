using System.Collections.Concurrent;
using System.Text.Json;
using RabbidLab.Shared;

namespace RabbidLab.Server;

/// <summary>every computer's inventory, one file each in the Inventory folder</summary>
public sealed partial class Inventories(DataFolder folder, TimeProvider clock)
{
    private readonly string directory = Path.Combine(folder.Path, "Inventory");
    private readonly ConcurrentDictionary<string, DeviceInventory?> known = new();
    private readonly Lock gate = new();

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    /// <summary>null when its client hasn't sent one</summary>
    public DeviceInventory? Get(string id) => known.GetOrAdd(id, Read);

    public void Set(string id, DeviceInventory inventory)
    {
        if (PathOf(id) is null)
        {
            return;
        }

        CutToSize(inventory);
        var now = Now;
        inventory.Received = now;
        lock (gate)
        {
            if (inventory.Admins is not null)
            {
                inventory.AdminsChecked = now;
            }

            if (Get(id) is { } last)
            {
                KeepLast(inventory, last);
            }

            Save(id, inventory);
        }
    }

    /// <summary>right after somebody listed or changed them</summary>
    public void SetAdmins(string id, List<WindowsMember> admins, List<WindowsAccount>? locals)
    {
        lock (gate)
        {
            if (Get(id) is not { } inventory)
            {
                return;
            }

            inventory.Admins = Members(admins);
            if (locals is not null)
            {
                inventory.Locals = Accounts(locals);
            }

            inventory.AdminsChecked = Now;
            Save(id, inventory);
        }
    }

    /// <summary>drives come with every check-in, so disk alerts don't wait for the daily inventory</summary>
    public void SetDisks(string id, List<DeviceDisk> disks)
    {
        var current = UsableDisks(disks);
        lock (gate)
        {
            if (Get(id) is not { } inventory)
            {
                return;
            }

            // a write every 5 minutes for every computer adds up, only a whole percent is worth one
            var changed = DiskUse(current) != DiskUse(inventory.Disks.Where(disk => disk.Total > 0));
            inventory.Disks = current;
            if (changed)
            {
                Save(id, inventory);
            }
        }
    }

    /// <summary>the client looked again and nothing changed, false when we have none</summary>
    public bool Same(string id)
    {
        lock (gate)
        {
            if (Get(id) is not { } inventory)
            {
                return false;
            }

            inventory.Received = Now;
            Save(id, inventory);
            return true;
        }
    }

    public void Forget(string id)
    {
        lock (gate)
        {
            known.TryRemove(id, out _);
            if (PathOf(id) is { } path && File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    // older clients don't send everything, and some of it is only read once a day
    private static void KeepLast(DeviceInventory inventory, DeviceInventory last)
    {
        if (inventory.Admins is null)
        {
            inventory.Admins = last.Admins;
            inventory.Locals = last.Locals;
            inventory.AdminsChecked = last.AdminsChecked;
        }

        // a client that just started hasn't heard from Windows Update yet
        if (inventory.MissingChecked is null && last.MissingChecked is not null)
        {
            inventory.Missing = last.Missing;
            inventory.MissingChecked = last.MissingChecked;
        }

        inventory.Nics ??= last.Nics;
        inventory.History ??= last.History;
        inventory.GroupPolicy ??= last.GroupPolicy;
        inventory.Hardening ??= last.Hardening;
    }

    private static string DiskUse(IEnumerable<DeviceDisk> disks) =>
        string.Join('|', disks.Select(disk => $"{disk.Name}:{disk.Total}:{(disk.Total - disk.Free) * 100 / disk.Total}"));

    private void Save(string id, DeviceInventory inventory)
    {
        if (PathOf(id) is not { } path)
        {
            return;
        }

        Directory.CreateDirectory(directory);
        File.WriteAllBytes(path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(inventory, JsonStyle.Compact));
        File.Move(path + ".tmp", path, overwrite: true);
        known[id] = inventory;
    }

    private DeviceInventory? Read(string id)
    {
        if (PathOf(id) is not { } path || !File.Exists(path))
        {
            return null;
        }

        try
        {
            var inventory = JsonSerializer.Deserialize<DeviceInventory>(File.ReadAllBytes(path), JsonStyle.Compact);

            // saved before we knew these aren't errors
            inventory?.GroupPolicy?.Errors.RemoveAll(error => GpNoise(error.Text));
            return inventory;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // the client sends it again within hours
            return null;
        }
    }

    // ids are ours and hex, anything else gets no file
    private string? PathOf(string id) =>
        id.Length is > 0 and <= 64 && id.All(char.IsAsciiLetterOrDigit) ? Path.Combine(directory, id + ".json") : null;
}
