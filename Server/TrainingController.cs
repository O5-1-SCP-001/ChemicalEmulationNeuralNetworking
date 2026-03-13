using System;
using Microsoft.AspNetCore.Http;
using CHEMICALEMULATION.ClassLibrary.NeuralNet;

namespace CHEMICALEMULATION.Server
{
    // Lightweight training endpoint helper - trains a layer on supplied synthetic or uploaded data
    public static class TrainingController
    {
        public static TrainableLayer TrainFromCsv(System.IO.Stream csvStream, int inputSize, int epochs = 100, double lr = 0.1)
        {
            // parse CSV with lines of `x0,x1,...,y` per row
            var inputs = new System.Collections.Generic.List<double[]>();
            var targets = new System.Collections.Generic.List<double>();

            using var sr = new System.IO.StreamReader(csvStream);
            while (!sr.EndOfStream)
            {
                var line = sr.ReadLine();
                if (string.IsNullOrWhiteSpace(line)) continue;
                var parts = line.Split(',');
                if (parts.Length < 2) continue;
                var arr = new double[inputSize];
                for (int i = 0; i < inputSize && i < parts.Length - 1; i++) arr[i] = double.Parse(parts[i], System.Globalization.CultureInfo.InvariantCulture);
                var y = double.Parse(parts[parts.Length - 1], System.Globalization.CultureInfo.InvariantCulture);
                inputs.Add(arr);
                targets.Add(y);
            }

            var layer = new TrainableLayer(inputSize);
            Trainer.Train(layer, inputs, targets, lr: lr, epochs: epochs, batchSize: Math.Max(1, inputs.Count / 10), lrDecay: 0.001);
            return layer;
        }
    }
}
