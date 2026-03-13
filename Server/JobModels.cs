using System;
using System.Collections.Generic;

namespace CHEMICALEMULATION.Server
{
    public enum JobStatus { Pending, Running, Completed, Failed, Cancelled }

    public sealed class JobInfo
    {
        public string Id { get; init; } = Guid.NewGuid().ToString("D");
        public JobStatus Status { get; set; } = JobStatus.Pending;
        public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
        public DateTime? StartedAt { get; set; }
        public DateTime? FinishedAt { get; set; }
        public string? ErrorMessage { get; set; }
        public List<string> Outputs { get; } = new();
        public List<string> Logs { get; } = new();
        public string? ModelPath { get; set; }
        // Progress value in [0,1]
        public double Progress { get; set; }
        public string ParamSpec { get; set; } = string.Empty;
    }
}
