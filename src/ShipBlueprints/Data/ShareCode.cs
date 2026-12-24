using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace ShipBlueprints.Data
{
    /// <summary>
    /// A blueprint as one line of text that can be pasted into a chat: the marker, the compressed JSON
    /// in base64, and a closing semicolon. Plain base64 has none of the characters Discord formats
    /// (* _ ~ | `), and the semicolon shows when a code was cut short. The packed bytes start with a
    /// checksum of the JSON, because a wrong character often still unpacks, to a slightly different rig.
    ///
    /// The picture is not in it. At over 100 KB it would not fit in a message.
    /// </summary>
    internal static class ShareCode
    {
        private const string Marker = "SHIPRIG1:";
        private const char End = ';';

        // Codes come from other people. A real one is a few KB, and about 20 KB of JSON.
        private const int MaxText = 512 * 1024;
        private const int MaxJson = 1024 * 1024;

        public static string Encode(Blueprint blueprint)
        {
            byte[] json = new UTF8Encoding(false).GetBytes(Json.Write(blueprint, compact: true));
            using (var packed = new MemoryStream())
            {
                packed.Write(Checksum(json), 0, ChecksumLength);
                using (var deflate = new DeflateStream(packed, CompressionMode.Compress, true)) deflate.Write(json, 0, json.Length);
                return Marker + Convert.ToBase64String(packed.ToArray()) + End;
            }
        }

        /// <summary>
        /// The JSON in some text: a code, with anything around it and line breaks inside it, or a
        /// blueprint file's own contents. Throws FormatException with a line for the player.
        /// </summary>
        public static string Decode(string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) throw new FormatException("The clipboard has no text in it. Copy a blueprint code first.");
            if (text.Length > MaxText) throw new FormatException("The clipboard text is too long to be a blueprint code.");
            if (text[0] == '{') return text;

            int start = text.IndexOf(Marker, StringComparison.Ordinal);
            if (start < 0) throw new FormatException("The clipboard does not hold a blueprint code.");
            start += Marker.Length;
            int end = text.IndexOf(End, start);
            if (end < 0) throw new FormatException("The end of the code is missing. Copy all of it, up to the semicolon.");

            try
            {
                // FromBase64String skips white space.
                using (var packed = new MemoryStream(Convert.FromBase64String(text.Substring(start, end - start))))
                using (var inflate = new DeflateStream(packed, CompressionMode.Decompress))
                using (var json = new MemoryStream())
                {
                    var expected = new byte[ChecksumLength];
                    if (packed.Read(expected, 0, ChecksumLength) != ChecksumLength) throw new InvalidDataException("too short");

                    var buffer = new byte[8192];
                    int read;
                    while ((read = inflate.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        json.Write(buffer, 0, read);
                        if (json.Length > MaxJson) throw new InvalidDataException("too large");
                    }

                    byte[] bytes = json.ToArray();
                    byte[] actual = Checksum(bytes);
                    for (int i = 0; i < ChecksumLength; i++)
                    {
                        if (actual[i] != expected[i]) throw new InvalidDataException("checksum");
                    }
                    return new UTF8Encoding(false, true).GetString(bytes);
                }
            }
            catch (Exception e) when (e is FormatException || e is IOException || e is InvalidDataException || e is ArgumentException)
            {
                throw new FormatException("The code is damaged. Ask for it again.", e);
            }
        }

        private const int ChecksumLength = 4;

        /// <summary>FNV-1a, 32 bits, low byte first.</summary>
        private static byte[] Checksum(byte[] bytes)
        {
            uint hash = 2166136261;
            foreach (byte b in bytes) hash = unchecked((hash ^ b) * 16777619);
            return new[] { (byte)hash, (byte)(hash >> 8), (byte)(hash >> 16), (byte)(hash >> 24) };
        }
    }
}
