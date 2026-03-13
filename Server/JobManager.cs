using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CHEMICALEMULATION.ClassLibrary.Experiments;

namespace CHEMICALEMULATION.Server
{
    public sealed class JobManager : IDisposable
    {
        private readonly ConcurrentQueue<(string jobId, ExperimentConfig config)> _queue = new();
        private readonly ConcurrentDictionary<string, JobInfo> _jobs = new();
        private readonly ConcurrentDictionary<string, CancellationTokenSource> _jobCts = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _workerTask;
        private readonly JobStore _store;

        private readonly WebSocketHub? _hub;

        public JobManager(ParameterSweepRunner runner, WebSocketHub hub)
        {
            Runner = runner ?? throw new ArgumentNullException(nameof(runner));
            _store = new JobStore();
            // load persisted jobs
            LoadJobsFromFile();
            _workerTask = Task.Run(() => WorkerLoopAsync(_cts.Token));
            _hub = hub;
        }

        public ParameterSweepRunner Runner { get; }

        public IReadOnlyCollection<JobInfo> ListJobs() => new List<JobInfo>(_jobs.Values).AsReadOnly();

        public JobInfo? GetJob(string id) => _jobs.TryGetValue(id, out var j) ? j : null;

        public string Enqueue(ExperimentConfig cfg)
        {
            var job = new JobInfo();
            job.ParamSpec = string.Empty;
            _jobs[job.Id] = job;
            // create a per-job CTS linked to global cancellation
            var linked = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            _jobCts[job.Id] = linked;
            _queue.Enqueue((job.Id, cfg));
            SaveJobsToFile();
            return job.Id;
        }

        private async Task WorkerLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    if (_queue.TryDequeue(out var item))
                    {
                        var (jobId, cfg) = item;
                        if (!_jobs.TryGetValue(jobId, out var job)) continue;
                        job.Status = JobStatus.Running;
                        job.StartedAt = DateTime.UtcNow;
                        try
                        {
                            // run the sweep and capture outputs with logging
                            var ctsForJob = _jobCts.TryGetValue(jobId, out var jobCts) ? jobCts.Token : ct;
                            // logger appends to job logs and persists intermittently
                            void Log(string m)
                            {
                                job.Logs.Add($"[{DateTime.UtcNow:O}] {m}");
                                // parse progress messages
                                if (m.StartsWith("progress:", StringComparison.OrdinalIgnoreCase))
                                {
                                    if (double.TryParse(m.Substring("progress:".Length), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v))
                                    {
                                        job.Progress = Math.Max(0.0, Math.Min(1.0, v));
                                    }
                                }
                                // save occasionally
                                if (job.Logs.Count % 10 == 0)
                                    _store.SaveJob(job);
                            }

                            var outputs = Runner.RunSweep(cfg, ctsForJob, Log);
                            if (!string.IsNullOrEmpty(outputs))
                            {
                                foreach (var p in outputs.Split(';', StringSplitOptions.RemoveEmptyEntries))
                                    job.Outputs.Add(p);
                            }

                            // broadcast final job update via WebSocket hub if available
                            try
                            {
                                if (_hub != null)
                                {
                                    var msg = System.Text.Json.JsonSerializer.Serialize(new { jobId = job.Id, status = job.Status.ToString(), progress = job.Progress });
                                    await _hub.BroadcastAsync(job.Id, msg, ct);
                                }
                            }
                            catch { }

                            job.Status = JobStatus.Completed;
                            job.FinishedAt = DateTime.UtcNow;
                            _store.SaveJob(job);
                        }
                        catch (OperationCanceledException)
                        {
                            job.Status = JobStatus.Cancelled;
                            job.FinishedAt = DateTime.UtcNow;
                            _store.SaveJob(job);
                        }
                        catch (Exception ex)
                        {
                            job.Status = JobStatus.Failed;
                            job.ErrorMessage = ex.Message;
                            job.FinishedAt = DateTime.UtcNow;
                            _store.SaveJob(job);
                        }
                    }
                    else
                    {
                        await Task.Delay(500, ct);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        public bool CancelJob(string id)
        {
            if (_jobCts.TryGetValue(id, out var cts))
            {
                try
                {
                    cts.Cancel();
                }
                catch { }

                if (_jobs.TryGetValue(id, out var job))
                {
                    job.Status = JobStatus.Cancelled;
                    job.FinishedAt = DateTime.UtcNow;
                    _store.SaveJob(job);
                }

                return true;
            }

            return false;
        }

        private void SaveJobsToFile()
        {
            // no-op; persistence handled by JobStore
        }

        private void LoadJobsFromFile()
        {
            try
            {
                foreach (var j in _store.LoadJobs())
                {
                    _jobs[j.Id] = j;
                    _jobCts[j.Id] = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                }
            }
            catch { }
        }
        public void Dispose()
        {
            _cts.Cancel();
            try { _workerTask.Wait(2000); } catch { }
            _cts.Dispose();
        }
    }
}
