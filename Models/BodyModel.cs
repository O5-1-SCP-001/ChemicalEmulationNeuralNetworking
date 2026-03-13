using System;

namespace CHEMICALEMULATION.Models
{
    public class BodyModel
    {
        private readonly double _persistenceHours;
        private readonly double _externalSuppression;

        private double _arousal;
        private double _mood;
        private double _clarity;

        public BodyModel(
            double persistenceHours,
            double externalSuppression,
            double baselineArousal,
            double baselineMood,
            double baselineClarity)
        {
            _persistenceHours = Math.Max(0.1, persistenceHours);
            _externalSuppression = Math.Clamp(externalSuppression, 0.0, 1.0);

            _arousal = Clamp01(baselineArousal);
            _mood = Clamp01(baselineMood);
            _clarity = Clamp01(baselineClarity);
        }

        public NeuralOutput Advance(double occupancy, double deltaHours)
        {
            var targetArousal = Sigmoid(-0.80 + occupancy * 1.80);
            var targetMood = Sigmoid(-0.40 + occupancy * 1.20);
            var targetClarity = Sigmoid(0.60 - occupancy * 1.10);

            _arousal = Relax(_arousal, targetArousal, deltaHours, _persistenceHours);
            _mood = Relax(_mood, targetMood, deltaHours, _persistenceHours);
            _clarity = Relax(_clarity, targetClarity, deltaHours, _persistenceHours);

            var reportedArousal = ApplySuppression(_arousal, _externalSuppression);
            var reportedMood = ApplySuppression(_mood, _externalSuppression * 0.85);
            var reportedClarity = ApplySuppression(_clarity, _externalSuppression * 0.50);

            return new NeuralOutput(
                Arousal: Clamp01(reportedArousal),
                Mood: Clamp01(reportedMood),
                Clarity: Clamp01(reportedClarity));
        }

        private static double Relax(double current, double target, double deltaHours, double tauHours)
        {
            var alpha = 1.0 - Math.Exp(-deltaHours / tauHours);
            return current + (target - current) * alpha;
        }

        private static double ApplySuppression(double signal, double suppression)
        {
            return signal * (1.0 - suppression);
        }

        private static double Sigmoid(double x) => 1.0 / (1.0 + Math.Exp(-x));
        private static double Clamp01(double value) => Math.Clamp(value, 0.0, 1.0);
    }

    public record NeuralOutput(double Arousal, double Mood, double Clarity);
}