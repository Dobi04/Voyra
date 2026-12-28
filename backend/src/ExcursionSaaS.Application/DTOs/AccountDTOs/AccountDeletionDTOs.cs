using System.ComponentModel.DataAnnotations;

namespace ExcursionSaaS.Application.DTOs.AccountDTOs
{
    public class AccountDeletionPreviewDTO
    {
        /// <summary>When the data would be deleted permanently, if the account were deleted now.</summary>
        public DateTime DeletionDate { get; set; }
        /// <summary>The only active administrator cannot delete the account.</summary>
        public bool IsLastAdministrator { get; set; }
        public bool HasPassword { get; set; }
        public bool HasMfa { get; set; }
        public List<OrganisationToTransferDTO> Organisations { get; set; } = [];
    }

    public class OrganisationToTransferDTO
    {
        public int OrganisationId { get; set; }
        public string OrganisationName { get; set; } = string.Empty;
        /// <summary>Active members other than the owner. Only they can be chosen.</summary>
        public int OtherMembersCount { get; set; }
        /// <summary>Who gets the first offer when the owner chooses nobody. Null when there is no Manager.</summary>
        public string? FirstCandidate { get; set; }
    }

    public class DeleteAccountDTO
    {
        [MaxLength(128)]
        public string? Password { get; set; }

        /// <summary>From the app, the recovery codes or an email. Not needed when a Google confirmation is enough.</summary>
        [MaxLength(40)]
        public string? Code { get; set; }

        /// <summary>Must contain every organisation that the user owns, so nothing happens to one the user has not seen.</summary>
        [Required]
        public List<OrganisationChoiceDTO> Organisations { get; set; } = [];
    }

    public class OrganisationChoiceDTO
    {
        public int OrganisationId { get; set; }
        /// <summary>The member who gets the first offer. Null means that Voyra decides.</summary>
        public int? SuccessorId { get; set; }
        /// <summary>Needed when nobody would get an offer: the user knows that the organisation will be deleted.</summary>
        public bool AcceptsDeletion { get; set; }
    }

    public class AccountDeletedDTO
    {
        public DateTime DeletionDate { get; set; }
    }

    public class AccountRestoreDTO
    {
        public string Username { get; set; } = string.Empty;
        public DateTime DeletionDate { get; set; }
    }
}
