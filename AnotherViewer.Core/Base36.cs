using System;
using System.Text;

namespace AnotherViewer.Core
{
    /// <summary>
    /// Base-36 encoding utilities
    /// </summary>
    public static class Base36
    {
        private const string Characters = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";

        /// <summary>
        /// Encodes a number to base-36 string
        /// </summary>
        /// <param name="number">Number to encode</param>
        /// <returns>Base-36 encoded string</returns>
        public static string Encode(long number)
        {
            if (number == 0)
                return "0";

            var sb = new StringBuilder();
            while (number > 0)
            {
                sb.Insert(0, Characters[(int)(number % 36)]);
                number /= 36;
            }
            return sb.ToString();
        }

        /// <summary>
        /// Decodes a base-36 string to number.
        /// Throws on invalid characters or values that overflow a 64-bit integer.
        /// </summary>
        /// <param name="input">Base-36 encoded string (digits 0-9 and letters A-Z, case-insensitive)</param>
        /// <returns>Decoded number</returns>
        /// <exception cref="FormatException">Input contains characters outside 0-9A-Za-z.</exception>
        /// <exception cref="OverflowException">Decoded value does not fit in a long.</exception>
        public static long Decode(string input)
        {
            if (string.IsNullOrEmpty(input))
                return 0;

            long result = 0;
            foreach (char c in input)
            {
                int index = c switch
                {
                    >= '0' and <= '9' => c - '0',
                    >= 'A' and <= 'Z' => c - 'A' + 10,
                    >= 'a' and <= 'z' => c - 'a' + 10,
                    _ => -1
                };
                if (index < 0)
                    throw new FormatException($"Invalid base-36 character '{c}' in \"{input}\".");

                if (result > (long.MaxValue - index) / 36)
                    throw new OverflowException($"Base-36 value \"{input}\" overflows a 64-bit integer.");
                result = result * 36 + index;
            }
            return result;
        }

        /// <summary>
        /// Tries to decode a base-36 string to number without throwing.
        /// </summary>
        /// <param name="input">Base-36 encoded string</param>
        /// <param name="result">The decoded value when successful</param>
        /// <returns>True if the input is a valid base-36 integer that fits in a long</returns>
        public static bool TryDecode(string input, out long result)
        {
            try
            {
                result = Decode(input);
                return true;
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                result = 0;
                return false;
            }
        }
    }
}