using System;
using System.Globalization;

namespace Soondot.Baseball.Statistics
{
    public static class InningsPitchedFormatter
    {
        public static string Format(int totalOuts)
        {
            if (totalOuts < 0)
                throw new ArgumentOutOfRangeException(nameof(totalOuts));

            return (totalOuts / 3).ToString(CultureInfo.InvariantCulture) + "." +
                   (totalOuts % 3).ToString(CultureInfo.InvariantCulture);
        }
    }
}
