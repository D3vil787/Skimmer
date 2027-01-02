namespace Skimmer;

// Each wheel delta contributes a smooth pulse of velocity in log scale.
// Pulses overlap instead of braking towards a separate stop after each notch.
sealed class WheelMotion
{
    const double Duration = 0.34;
    readonly List<(double Distance, double Age)> pulses = new();
    public bool Active => pulses.Count != 0;

    public void Reset() => pulses.Clear();

    public double Push(double current, double previousGoal, double minimum, int delta)
    {
        if (delta == 0) return previousGoal;
        // Discard outstanding travel on reversal or when interrupting Z.
        if (!Active || Math.Sign(delta) != Math.Sign(pulses[0].Distance))
        {
            Reset();
            previousGoal = current;
        }
        double goal = Math.Clamp(previousGoal * Math.Pow(1.12, delta / 120.0), minimum, 8);
        if (goal == previousGoal) return goal;
        double distance = Math.Log(goal / previousGoal);
        if (pulses.Count > 0 && pulses[^1].Age == 0)
            pulses[^1] = (pulses[^1].Distance + distance, 0);
        else pulses.Add((distance, 0));
        return goal;
    }

    public double Advance(double goal, double seconds)
    {
        double remaining = 0;
        int keep = 0;
        for (int i = 0; i < pulses.Count; i++)
        {
            var (distance, age) = pulses[i];
            age += seconds;
            if (age >= Duration) continue;
            pulses[keep++] = (distance, age);
            // Integral of 1 - cos(2πt). Sampling the integral makes total
            // travel independent of frame rate, even after a delayed frame.
            double t = age / Duration;
            remaining += distance * (1 - t + Math.Sin(Math.Tau * t) / Math.Tau);
        }
        pulses.RemoveRange(keep, pulses.Count - keep);
        return goal * Math.Exp(-remaining);
    }
}
