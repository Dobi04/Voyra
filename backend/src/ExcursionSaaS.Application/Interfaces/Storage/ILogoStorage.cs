namespace ExcursionSaaS.Application.Interfaces.Storage
{
    public interface ILogoStorage
    {
        Task<string> SaveAsync(Stream content, string extension, CancellationToken cancellationToken);

        /// <summary>Deletes a logo that was saved here. Ignores any other URL and a file that no longer exists. Failures are only logged.</summary>
        void Delete(string url);
    }
}
