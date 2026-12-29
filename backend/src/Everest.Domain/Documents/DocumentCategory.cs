namespace Everest.Domain.Documents;

public enum DocumentCategory
{
    /// <summary>An agent's papers. These stay in agent_documents; the category only appears in the index.</summary>
    Agent,

    /// <summary>Employee contracts: Human Resources only.</summary>
    Employee,

    University,

    Company,

    /// <summary>تسليم واستلام</summary>
    Handover,

    CompanyInfo,

    /// <summary>A receipt or proof covering one or many records, which its links name (R10-01).</summary>
    Receipt,
}
