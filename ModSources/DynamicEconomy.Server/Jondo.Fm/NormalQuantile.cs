namespace Jondo.Fm;

public sealed partial class NaturalSimulator
{
    // Coefficients d'AS 241 (Wichura) pour les deux régions couvertes par ±3 écarts types.
    private static double CenteredTarget(PythonRandom rng, double min, double max)
    {
        double p = rng.Uniform(0.0013498980316300959, 0.9986501019683699);
        double q = p - 0.5;
        double quantile;
        if (Math.Abs(q) <= 0.425)
        {
            double r = 0.180625 - q * q;
            quantile = q * Polynomial(r, [3.387132872796366608, 133.14166789178437745, 1971.5909503065514427,
                13731.693765509461, 45921.95393154987, 67265.7709270087, 33430.57558358813, 2509.0809287301227]) /
                Polynomial(r, [1, 42.31333070160091, 687.1870074920579, 5394.196021424751,
                    21213.794301586597, 39307.89580009271, 28729.085735721943, 5226.495278852854]);
        }
        else
        {
            double r = Math.Sqrt(-Math.Log(q < 0 ? p : 1 - p)) - 1.6;
            quantile = Math.CopySign(Polynomial(r, [1.4234371107496835, 4.630337846156546, 5.769497221460691,
                3.6478483247632045, 1.2704582524523684, 0.2417807251774506, 0.022723844989269184, 0.0007745450142783414]) /
                Polynomial(r, [1, 2.053191626637759, 1.6763848301838038, 0.6897673349851000,
                    0.14810397642748008, 0.015198666563616457, 0.0005475938084995345, 1.0507500716444169e-9]), q);
        }
        return min + (max - min) * (quantile + 3) / 6;
    }

    private static double Polynomial(double x, ReadOnlySpan<double> coefficients)
    {
        double result = coefficients[^1];
        for (int i = coefficients.Length - 2; i >= 0; i--)
            result = result * x + coefficients[i];
        return result;
    }
}
