using RayedDeck.Core;

namespace RayedDeck.Tests;

public class NetworkAddressesTests
{
    // Symbolic addresses: the selection logic works on the flags, and no
    // real network's addresses belong in the test suite.
    private static AdapterAddress Adapter(
        string name, string address, bool isPrivate = true, bool gateway = false) =>
        new(name, address, isPrivate, gateway);

    [Fact]
    public void TheAdapterWithTheDefaultGatewayIsPrimary()
    {
        // Virtual adapters listed first, as Windows often reports them; the
        // real connection is the one that knows where the router is.
        var selected = NetworkAddresses.Select(
        [
            Adapter("Virtual switch", "address-virtual"),
            Adapter("Ethernet", "address-home", gateway: true),
            Adapter("VPN tunnel", "address-tunnel"),
        ]);

        Assert.Equal("address-home", selected.Primary?.Address);
        Assert.Equal("Ethernet", selected.Primary?.AdapterName);
        // The rest stay listed, labelled, in the order Windows gave them.
        Assert.Equal(
            ["address-virtual", "address-tunnel"],
            selected.Others.Select(a => a.Address));
    }

    [Fact]
    public void WithoutAnyGatewayTheFirstPrivateAddressLeads()
    {
        var selected = NetworkAddresses.Select(
        [
            Adapter("Ethernet", "address-a"),
            Adapter("Wi-Fi", "address-b"),
        ]);

        Assert.Equal("address-a", selected.Primary?.Address);
        Assert.Equal(["address-b"], selected.Others.Select(a => a.Address));
    }

    [Fact]
    public void PublicAddressesAreNotCandidatesWhenAPrivateOneExists()
    {
        var selected = NetworkAddresses.Select(
        [
            Adapter("Ethernet", "address-public", isPrivate: false, gateway: true),
            Adapter("Wi-Fi", "address-home"),
        ]);

        Assert.Equal("address-home", selected.Primary?.Address);
        Assert.Empty(selected.Others);
    }

    [Fact]
    public void PublicOnlyMachinesStillGetTheirAddress()
    {
        var selected = NetworkAddresses.Select(
        [
            Adapter("Ethernet", "address-public", isPrivate: false, gateway: true),
        ]);

        Assert.Equal("address-public", selected.Primary?.Address);
        Assert.Empty(selected.Others);
    }

    [Fact]
    public void DuplicateAddressesKeepTheReportWithTheGateway()
    {
        var selected = NetworkAddresses.Select(
        [
            Adapter("Bridge", "address-home"),
            Adapter("Ethernet", "address-home", gateway: true),
        ]);

        Assert.Equal("Ethernet", selected.Primary?.AdapterName);
        Assert.Empty(selected.Others);
    }

    [Fact]
    public void NoAddressesMeansNoPrimary()
    {
        var selected = NetworkAddresses.Select([]);

        Assert.Null(selected.Primary);
        Assert.Empty(selected.Others);
    }
}
