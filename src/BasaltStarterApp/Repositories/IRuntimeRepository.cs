using BasaltStarterApp.Models;

namespace BasaltStarterApp.Repositories;

public interface IRuntimeRepository
{
    Task<List<Runtime>> GetAllAsync();
    Task<Runtime> UpsertAsync(Runtime runtime);
    Task DeleteAsync(int id);
}
