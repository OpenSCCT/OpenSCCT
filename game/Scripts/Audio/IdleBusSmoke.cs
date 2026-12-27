using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using OpenScctGame.Smoke;

namespace OpenScctGame.Audio;

/// <summary>
/// A bus that falls silent and is used again gives only the new sound. Godot does not clear the buffer of an idle bus:
/// an effect that asks to run on silence is then fed its own output, block after block. The room reverb and the
/// headphone stage both have more than unit gain round that loop. They grew without limit, unheard, until the next
/// sound opened the bus and let it all out as a screech.
/// </summary>
public sealed class IdleBusSmoke : SmokeTest
{
    public const string TestName = "idle-audio-bus";
    private const double IdleSeconds = 9;
    private const float Blip = 0.01f;
    private readonly List<Lane> _lanes = [];
    private double _began;
    private int _phase;

    public override string Name => TestName;

    private sealed record Lane(string Name, string Bus, AudioEffect Effect, AudioStreamPlayer Player, AudioMixCapture Capture);

    public override SmokeResult Step(SmokeContext context)
    {
        AudioPeaks.Quiet();
        if (_phase == 0)
        {
            EaxEnvironment live = EaxEnvironment.FromParameters(new Dictionary<string, float>
            {
                ["EnvironmentSize"] = 20, ["Room"] = 0, ["RoomHF"] = 0, ["DecayTime"] = 3, ["Reflections"] = 0, ["Reverb"] = 1000,
            });
            Add(context, "room", "ScctEaxReverbEffect", "configure_eax", live.ToEaxArray());
            Add(context, "headphones", "ScctBinauralEffect", "configure", [0.7f, 0, -0.7f, 1]);
            Add(context, "source", "ScctEaxSourceFilter", "configure", [1, 1, 5000]);
            Play(Noise(0.25f, 0.3f));
            Next(context, 1);
        }

        foreach (Lane lane in _lanes) lane.Capture.Sample();
        double elapsed = context.ElapsedSeconds - _began;
        if (_phase == 1 && elapsed > IdleSeconds)
        {
            foreach (Lane lane in _lanes)
                if (lane.Capture.Energy() <= 0) return Finish(SmokeResult.Fail($"The {lane.Name} effect gave no sound at all."));
            AudioServer.Lock();
            try { foreach (Lane lane in _lanes) lane.Capture.Reset(); }
            finally { AudioServer.Unlock(); }
            Play(Noise(0.05f, Blip));
            Next(context, 2);
            return SmokeResult.Running;
        }

        if (_phase != 2 || elapsed < 1) return SmokeResult.Running;
        var levels = new List<string>();
        bool loud = false;
        foreach (Lane lane in _lanes)
        {
            float peak = 0;
            foreach (Vector2 frame in lane.Capture.Samples)
            {
                float sample = Math.Max(Math.Abs(frame.X), Math.Abs(frame.Y));
                peak = float.IsFinite(sample) ? Math.Max(peak, sample) : float.PositiveInfinity;
            }

            loud |= !(peak < Blip * 20);
            levels.Add($"{lane.Name} {peak:G3}");
        }

        string report = $"a {Blip} blip after {IdleSeconds} s idle: {string.Join(", ", levels)}";
        return Finish(loud ? SmokeResult.Fail("An idle bus built up a runaway signal; " + report) : SmokeResult.Pass(report));
    }

    private void Next(SmokeContext context, int phase)
    {
        _phase = phase;
        _began = context.ElapsedSeconds;
    }

    private void Add(SmokeContext context, string name, string type, string method, float[] values)
    {
        string bus = "IdleBusSmoke-" + name;
        AudioServer.AddBus();
        int index = AudioServer.BusCount - 1;
        AudioServer.SetBusName(index, bus);
        AudioServer.SetBusSend(index, "Master");
        var effect = (AudioEffect)ClassDB.Instantiate(type).AsGodotObject();
        if (!effect.Call(method, values).AsBool()) throw new InvalidOperationException($"{type} refused its settings.");
        AudioServer.AddBusEffect(index, effect);
        // After the bus: what it sends on, and only while it is in use.
        string output = bus + "-out";
        AudioServer.AddBus(index);
        AudioServer.SetBusName(index, output);
        AudioServer.SetBusSend(index, "Master");
        AudioServer.SetBusSend(AudioServer.GetBusIndex(bus), output);
        var player = new AudioStreamPlayer { Bus = bus };
        context.Tree.Root.AddChild(player);
        _lanes.Add(new Lane(name, bus, effect, player, new AudioMixCapture(output)));
    }

    private void Play(AudioStreamWav stream)
    {
        foreach (Lane lane in _lanes)
        {
            lane.Player.Stream = stream;
            lane.Player.Play();
        }
    }

    private static AudioStreamWav Noise(float seconds, float level)
    {
        var random = new Random(4);
        int rate = (int)AudioServer.GetMixRate();
        using var pcm = new MemoryStream();
        using var writer = new BinaryWriter(pcm);
        for (int i = 0; i < seconds * rate; i++) writer.Write((short)((random.NextDouble() * 2 - 1) * level * short.MaxValue));
        return new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = rate, Data = pcm.ToArray() };
    }

    private SmokeResult Finish(SmokeResult result)
    {
        foreach (Lane lane in _lanes)
        {
            lane.Player.Stop();
            lane.Player.QueueFree();
            lane.Capture.Dispose();
            AudioServer.RemoveBus(AudioServer.GetBusIndex(lane.Bus));
            AudioServer.RemoveBus(AudioServer.GetBusIndex(lane.Bus + "-out"));
            lane.Effect.Dispose();
        }

        return result;
    }
}
