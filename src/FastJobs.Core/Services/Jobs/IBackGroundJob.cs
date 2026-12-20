
namespace FastJobs;

public interface IBackGroundJob
{
    Task ExecuteAsync( CancellationToken token);
}

public class Nulljob : IBackGroundJob
{
    public async Task ExecuteAsync(CancellationToken token)
    {
        //Null job to do Nothing
        await Task.Delay(1, token); 
    }
}

