namespace ExcursionSaaS.Application.DTOs.GoogleDTOs
{
    public class GoogleStartDTO
    {
        /// <summary>The page to open after signing in. Anything except a short path inside the application is ignored.</summary>
        public string? ReturnPath { get; set; }
    }
}
