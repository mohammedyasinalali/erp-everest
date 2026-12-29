using Everest.Domain.Common;
using Everest.Domain.Files;

namespace Everest.Domain.Operations;

/// <summary>
/// The company's own settings that belong to no other record. There is one row, made the first time one is set.
/// The logo is uploaded from the settings page and kept with the other files, so it never sits in the code.
/// </summary>
public class CompanyProfile : Entity
{
    /// <summary>Shown on the sign-in page, the menu, the browser tab and the PDFs; null for the built-in one.</summary>
    public Guid? LogoFileId { get; private set; }

    public void SetLogo(StoredFile? file) => LogoFileId = file?.Id;
}
