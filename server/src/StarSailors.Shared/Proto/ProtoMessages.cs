using System;
using Google.Protobuf;

namespace StarSailors.Shared.Proto;

/// <summary>
/// Hand-written codecs for the <c>CommonDef</c> protobuf messages (see commondef.proto).
/// Field numbers are the client's <c>*FieldNumber</c> constants. Only the wire primitives of
/// Google.Protobuf are used, so no protoc step is needed to build the solution.
/// </summary>
public sealed class JsonPacket
{
    public int PacketID { get; set; }
    public byte[] BytesData { get; set; } = Array.Empty<byte>();

    public byte[] ToByteArray()
    {
        using var ms = new System.IO.MemoryStream();
        var o = new CodedOutputStream(ms);
        if (PacketID != 0) { o.WriteTag(1, WireFormat.WireType.Varint); o.WriteInt32(PacketID); }
        if (BytesData is { Length: > 0 }) { o.WriteTag(2, WireFormat.WireType.LengthDelimited); o.WriteBytes(ByteString.CopyFrom(BytesData)); }
        o.Flush();
        return ms.ToArray();
    }

    /// <summary>
    /// Strict parse: the whole buffer must be consumed and contain only fields 1 (varint) and
    /// 2 (bytes). Returns false for anything else, so plain JSON bodies are never mistaken for an envelope.
    /// </summary>
    public static bool TryParse(ReadOnlySpan<byte> data, out JsonPacket packet)
    {
        packet = null;
        if (data.Length == 0) return false;
        try
        {
            var result = new JsonPacket();
            var input = new CodedInputStream(data.ToArray());
            uint tag;
            while ((tag = input.ReadTag()) != 0)
            {
                switch (tag)
                {
                    case 8: result.PacketID = input.ReadInt32(); break;
                    case 18: result.BytesData = input.ReadBytes().ToByteArray(); break;
                    default: return false;
                }
            }
            if (!input.IsAtEnd) return false;
            packet = result;
            return true;
        }
        catch (InvalidProtocolBufferException)
        {
            return false;
        }
    }
}

/// <summary><c>CommonDef.ServerInfo</c>. All flag-like members are int32 on the wire, as in the client.</summary>
public sealed class ServerInfo
{
    public int ServerType { get; set; }
    public int ServerUID { get; set; }
    public string Ip { get; set; } = "";
    public int Port { get; set; }
    public int GameServerUID { get; set; }
    public int ChatServerUID { get; set; }
    public int CurUserCnt { get; set; }
    public int MaxUserCnt { get; set; }
    public int ChatServerChannel { get; set; }
    public int IsBlock { get; set; }
    public long NextUpdateTimeTicks { get; set; }
    public int IsOutOfService { get; set; }
    public int ActionType { get; set; }
    public int ForceAction { get; set; }

    public byte[] ToByteArray()
    {
        using var ms = new System.IO.MemoryStream();
        var o = new CodedOutputStream(ms);
        ProtoWriter.Int32(o, 1, ServerType);
        ProtoWriter.Int32(o, 2, ServerUID);
        ProtoWriter.String(o, 3, Ip);
        ProtoWriter.Int32(o, 4, Port);
        ProtoWriter.Int32(o, 5, GameServerUID);
        ProtoWriter.Int32(o, 6, ChatServerUID);
        ProtoWriter.Int32(o, 7, CurUserCnt);
        ProtoWriter.Int32(o, 8, MaxUserCnt);
        ProtoWriter.Int32(o, 9, ChatServerChannel);
        ProtoWriter.Int32(o, 10, IsBlock);
        ProtoWriter.Int64(o, 11, NextUpdateTimeTicks);
        ProtoWriter.Int32(o, 12, IsOutOfService);
        ProtoWriter.Int32(o, 13, ActionType);
        ProtoWriter.Int32(o, 14, ForceAction);
        o.Flush();
        return ms.ToArray();
    }

    public static ServerInfo Parse(byte[] data)
    {
        var r = new ServerInfo();
        var input = new CodedInputStream(data);
        uint tag;
        while ((tag = input.ReadTag()) != 0)
        {
            switch (WireFormat.GetTagFieldNumber(tag))
            {
                case 1: r.ServerType = input.ReadInt32(); break;
                case 2: r.ServerUID = input.ReadInt32(); break;
                case 3: r.Ip = input.ReadString(); break;
                case 4: r.Port = input.ReadInt32(); break;
                case 5: r.GameServerUID = input.ReadInt32(); break;
                case 6: r.ChatServerUID = input.ReadInt32(); break;
                case 7: r.CurUserCnt = input.ReadInt32(); break;
                case 8: r.MaxUserCnt = input.ReadInt32(); break;
                case 9: r.ChatServerChannel = input.ReadInt32(); break;
                case 10: r.IsBlock = input.ReadInt32(); break;
                case 11: r.NextUpdateTimeTicks = input.ReadInt64(); break;
                case 12: r.IsOutOfService = input.ReadInt32(); break;
                case 13: r.ActionType = input.ReadInt32(); break;
                case 14: r.ForceAction = input.ReadInt32(); break;
                default: input.SkipLastField(); break;
            }
        }
        return r;
    }
}

internal static class ProtoWriter
{
    public static void Int32(CodedOutputStream o, int field, int value)
    {
        if (value == 0) return;
        o.WriteTag(field, WireFormat.WireType.Varint);
        o.WriteInt32(value);
    }

    public static void Int64(CodedOutputStream o, int field, long value)
    {
        if (value == 0) return;
        o.WriteTag(field, WireFormat.WireType.Varint);
        o.WriteInt64(value);
    }

    public static void String(CodedOutputStream o, int field, string value)
    {
        if (string.IsNullOrEmpty(value)) return;
        o.WriteTag(field, WireFormat.WireType.LengthDelimited);
        o.WriteString(value);
    }
}
