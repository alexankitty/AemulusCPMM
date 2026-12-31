using System;
using System.Buffers.Binary;
using System.IO;

namespace AemulusModManager.Utilities.Chd;

internal static class FlacDecoder {
    private static readonly int[][] FixedCoefficients = [[], [1], [2, -1], [3, -3, 1], [4, -6, 4, -1]];

    public static void Decode(byte[] data, int start, Span<byte> output, bool isBigEndian) {
        var bits = new BitReader(data, start);
        while (output.Length > 0) {
            if (bits.Read(14) != 0x3FFE) throw new InvalidDataException();
            bits.Skip(2);
            var sizeCode = (int)bits.Read(4);
            var rateCode = bits.Read(4);
            var channels = bits.Read(4);
            bits.Skip(4);
            bits.Skip(Math.Max(0, int.LeadingZeroCount((int)~bits.Peek(8) << 24) - 1) * 8 + 8);
            var size = sizeCode switch { 1 => 192, < 6 => 576 << sizeCode - 2, 6 => (int)bits.Read(8) + 1, 7 => (int)bits.Read(16) + 1, _ => 256 << sizeCode - 8 };
            bits.Skip((rateCode == 12 ? 8 : rateCode is 13 or 14 ? 16 : 0) + 8);
            var left = ReadChannel(bits, size, channels == 9 ? 17 : 16);
            var right = ReadChannel(bits, size, channels is 8 or 10 ? 17 : 16);
            bits.AlignToByte();
            bits.Skip(16);
            for (var i = 0; i < size && output.Length > 0; i++) {
                var (a, b) = (left[i], right[i]);
                if (channels == 8) b = a - b;
                else if (channels == 9) a += b;
                else if (channels == 10) (a, b) = ((a * 2 + (b & 1) + b) >> 1, (a * 2 + (b & 1) - b) >> 1);
                WriteSample(output, (short)a, isBigEndian);
                WriteSample(output[2..], (short)b, isBigEndian);
                output = output[4..];
            }
        }
    }

    private static void WriteSample(Span<byte> output, short sample, bool isBigEndian) {
        if (isBigEndian) BinaryPrimitives.WriteInt16BigEndian(output, sample);
        else BinaryPrimitives.WriteInt16LittleEndian(output, sample);
    }

    private static int[] ReadChannel(BitReader bits, int size, int depth) {
        var samples = new int[size];
        var type = (int)bits.Read(7);
        var wasted = bits.Read(1) == 1 ? bits.ReadZeros() + 1 : 0;
        depth -= wasted;
        if (type == 0) Array.Fill(samples, bits.ReadSigned(depth));
        else if (type == 1) for (var i = 0; i < size; i++) samples[i] = bits.ReadSigned(depth);
        else {
            var order = type >= 32 ? type - 31 : type is >= 8 and <= 12 ? type - 8 : throw new InvalidDataException();
            for (var i = 0; i < order; i++) samples[i] = bits.ReadSigned(depth);
            var precision = type >= 32 ? (int)bits.Read(4) + 1 : 0;
            var shift = type >= 32 ? bits.ReadSigned(5) : 0;
            var coefficients = type >= 32 ? new int[order] : FixedCoefficients[order];
            if (type >= 32) for (var i = 0; i < order; i++) coefficients[i] = bits.ReadSigned(precision);
            ReadResidual(bits, samples, order);
            for (var i = order; i < size; i++) {
                long sum = 0;
                for (var j = 0; j < order; j++) sum += (long)coefficients[j] * samples[i - 1 - j];
                samples[i] += (int)(sum >> shift);
            }
        }
        if (wasted > 0) for (var i = 0; i < size; i++) samples[i] <<= wasted;
        return samples;
    }

    private static void ReadResidual(BitReader bits, int[] samples, int order) {
        var parameterBits = bits.Read(2) == 0 ? 4 : 5;
        var partitions = 1 << (int)bits.Read(4);
        for (int partition = 0, i = order; partition < partitions; partition++) {
            var parameter = (int)bits.Read(parameterBits);
            var isRaw = parameter == (1 << parameterBits) - 1;
            if (isRaw) parameter = (int)bits.Read(5);
            for (var end = samples.Length / partitions * (partition + 1); i < end; i++) {
                if (isRaw) {
                    samples[i] = bits.ReadSigned(parameter);
                    continue;
                }
                var value = (uint)bits.ReadZeros() << parameter | bits.Read(parameter);
                samples[i] = (int)(value >> 1) ^ -(int)(value & 1);
            }
        }
    }
}
