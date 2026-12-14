namespace ISA.Net
{
    /// <summary>IMA ADPCM(1 サンプル 4 ビット)。8kHz で 32kbps。先頭 3 バイトに予測値と段の番号を入れる</summary>
    public static class ImaAdpcm
    {
        static readonly int[] Index = { -1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8 };
        static readonly int[] Step =
        {
            7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143,
            157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552,
            1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487,
            12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767,
        };

        public struct State { public int predicted, index; }

        public static byte[] Encode(short[] pcm, int count, ref State s)
        {
            var o = new byte[3 + (count + 1) / 2];
            o[0] = (byte)(s.predicted & 0xFF);
            o[1] = (byte)((s.predicted >> 8) & 0xFF);
            o[2] = (byte)s.index;
            for (int i = 0; i < count; i++)
            {
                int step = Step[s.index];
                int diff = pcm[i] - s.predicted;
                int code = 0;
                if (diff < 0) { code = 8; diff = -diff; }
                int delta = step >> 3;
                if (diff >= step) { code |= 4; diff -= step; delta += step; }
                step >>= 1;
                if (diff >= step) { code |= 2; diff -= step; delta += step; }
                step >>= 1;
                if (diff >= step) { code |= 1; delta += step; }
                s.predicted += (code & 8) != 0 ? -delta : delta;
                s.predicted = s.predicted < -32768 ? -32768 : s.predicted > 32767 ? 32767 : s.predicted;
                s.index += Index[code];
                s.index = s.index < 0 ? 0 : s.index > 88 ? 88 : s.index;
                if ((i & 1) == 0) o[3 + i / 2] = (byte)code;
                else o[3 + i / 2] |= (byte)(code << 4);
            }
            return o;
        }

        /// <summary>復号して -1〜1 の値を out に足す。返り値はサンプル数</summary>
        public static int Decode(byte[] data, float[] output)
        {
            if (data == null || data.Length < 3) return 0;
            int predicted = (short)(data[0] | (data[1] << 8));
            int index = data[2] > 88 ? 88 : data[2];
            int n = System.Math.Min((data.Length - 3) * 2, output.Length);
            for (int i = 0; i < n; i++)
            {
                int code = (data[3 + i / 2] >> ((i & 1) * 4)) & 0xF;
                int step = Step[index];
                int delta = step >> 3;
                if ((code & 4) != 0) delta += step;
                if ((code & 2) != 0) delta += step >> 1;
                if ((code & 1) != 0) delta += step >> 2;
                predicted += (code & 8) != 0 ? -delta : delta;
                predicted = predicted < -32768 ? -32768 : predicted > 32767 ? 32767 : predicted;
                index += Index[code];
                index = index < 0 ? 0 : index > 88 ? 88 : index;
                output[i] = predicted / 32768f;
            }
            return n;
        }
    }
}
