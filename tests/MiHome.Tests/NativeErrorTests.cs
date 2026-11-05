using System.Text.Json.Nodes;
using MiHome.Interconnect.Client;
using Xunit;

namespace MiHome.Tests;

public sealed class NativeErrorTests
{
    // 实机抓到的原始报文（2026-11-05 20:59:40，openSharedDesktop 10 秒后）
    private const string ConflictPayload =
        """
        {"code":"NATIVE_OPERATION_FAILED","deviceId":"7a6b12a2","message":"Session preempt failed, concurrent business conflict","operationId":"open-shared-desktop-169141075-13","recoverable":true}
        """;

    [Fact]
    public void Parses_AllFields()
    {
        var error = NativeError.FromJson(JsonNode.Parse(ConflictPayload));

        Assert.Equal("NATIVE_OPERATION_FAILED", error.Code);
        Assert.Equal("Session preempt failed, concurrent business conflict", error.Message);
        Assert.Equal("7a6b12a2", error.DeviceId);
        Assert.Equal("open-shared-desktop-169141075-13", error.OperationId);
        Assert.True(error.Recoverable);
    }

    [Fact]
    public void ConflictMessage_IsRecognized()
        => Assert.True(NativeError.FromJson(JsonNode.Parse(ConflictPayload)).IsSessionConflict);

    [Theory]
    [InlineData("Device is already connecting")]
    [InlineData("Remote device shared desktop switch is off")]
    public void NonConflictMessages_AreNotConflicts(string message)
    {
        var error = NativeError.FromJson(JsonNode.Parse($$"""{"code":"NATIVE_OPERATION_FAILED","message":"{{message}}"}"""));

        Assert.False(error.IsSessionConflict);
    }

    [Fact]
    public void AlreadyConnecting_IsRecognized()
    {
        var error = NativeError.FromJson(
            JsonNode.Parse("""{"code":"NATIVE_OPERATION_FAILED","message":"Device is already connecting"}"""));

        Assert.True(error.IsAlreadyConnecting);
        Assert.False(error.IsRemoteSwitchOff);
    }

    [Fact]
    public void RemoteSwitchOff_IsRecognized()
    {
        var error = NativeError.FromJson(
            JsonNode.Parse("""{"code":"FEATURE_NOT_SUPPORTED","message":"Remote device shared desktop switch is off"}"""));

        Assert.True(error.IsRemoteSwitchOff);
    }

    [Fact]
    public void MissingPayload_YieldsEmptyError()
    {
        var error = NativeError.FromJson(null);

        Assert.Equal(string.Empty, error.Code);
        Assert.Null(error.Message);
        Assert.False(error.IsSessionConflict);
    }
}
