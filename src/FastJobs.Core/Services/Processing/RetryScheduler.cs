using FastJobs;
using FastJobs.Persistence;

internal  static class JobRetryScheduler
{
    public static async Task RescheduleAsync(
        IUnitOfWork unitOfWork,
        Job job,
        DateTimeOffset scheduledTime,
        IJobRepository jobRepository,
        StateHelpers stateHelpers,
        IScheduledJobRepository scheduledJobRepository,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        var stateId = await stateHelpers.UpdateJobStateAsync(
            unitOfWork,
            job.Id ?? 0,
            QueueStateTypes.Scheduled,
            reason ?? $"Job #{job.Id} Requeued for {scheduledTime:O}",
            $"Scheduled to {scheduledTime:O}",
            cancellationToken);

        job.RetryCount++;
        job.stateID = stateId;
        job.StateName = QueueStateTypes.Scheduled;
        var updatedJob = await jobRepository.UpdateByIdAsync(
            unitOfWork,
            job.Id ?? 0,
            "RetryCount = @RetryCount",
            job,
            cancellationToken);
        if (updatedJob == 0)
            throw new InvalidOperationException($"Job {job.Id} could not be updated with its retry count.");

        var existing = await scheduledJobRepository.GetByIdAsync(unitOfWork, job.Id ?? 0, cancellationToken);

        if (existing is null)
        {
            await scheduledJobRepository.InsertAsync(
                unitOfWork,
                new ScheduledJobInfo { JobId = job.Id ?? 0, ScheduledTo = scheduledTime },
                cancellationToken);
        }
        else
        {
            var updatedScheduledJob = await scheduledJobRepository.UpdateByIdAsync(
                unitOfWork,
                new ScheduledJobInfo {Id = existing.Id,  ScheduledTo = scheduledTime },
                cancellationToken);
            if (updatedScheduledJob == 0)
                throw new InvalidOperationException($"Scheduled job {existing.Id} could not be updated for retry.");
        }
    }
}