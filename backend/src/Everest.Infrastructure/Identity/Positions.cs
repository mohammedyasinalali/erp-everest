using Everest.Domain.Employees;

namespace Everest.Infrastructure.Identity;

/// <summary>
/// A company account's job in the organisation chart (EV 27 structure). The position decides the
/// account's role (management positions are <see cref="Roles.Admin"/>, every other one
/// <see cref="Roles.Staff"/>) and what it may do (<see cref="Permissions"/>). Agent accounts have none.
/// </summary>
public static class Positions
{
    /// <summary>Founder and CEO.</summary>
    public const string Ceo = "Ceo";

    /// <summary>Assistant CEO and financial supervisor: accounting, HR and quality.</summary>
    public const string Deputy = "Deputy";

    /// <summary>Runs one or more markets, chosen on the account.</summary>
    public const string MarketManager = "MarketManager";

    public const string AdmissionsManager = "AdmissionsManager";

    /// <summary>Document checks, applications and final registration.</summary>
    public const string AdmissionsOfficer = "AdmissionsOfficer";

    /// <summary>Direct sales manager.</summary>
    public const string SalesManager = "SalesManager";

    public const string SalesConsultant = "SalesConsultant";

    /// <summary>تثبيت ومتابعة: confirms and follows up registered students.</summary>
    public const string FollowUpOfficer = "FollowUpOfficer";

    public const string UniversityRelationsManager = "UniversityRelationsManager";

    /// <summary>Enters financial data (remote).</summary>
    public const string FinanceOfficer = "FinanceOfficer";

    public const string Marketing = "Marketing";

    public const string Hospitality = "Hospitality";

    /// <summary>Any other employee.</summary>
    public const string Employee = "Employee";

    public sealed record Info(string Name, string Role, Department Department, bool IsManager, bool RequiresTwoFactor);

    private static readonly Info[] Table =
    [
        new(Ceo, Roles.Admin, Department.Management, IsManager: true, RequiresTwoFactor: true),
        new(Deputy, Roles.Admin, Department.Management, IsManager: true, RequiresTwoFactor: true),
        new(MarketManager, Roles.Staff, Department.Agents, IsManager: true, RequiresTwoFactor: false),
        new(AdmissionsManager, Roles.Staff, Department.Admissions, IsManager: true, RequiresTwoFactor: false),
        new(AdmissionsOfficer, Roles.Staff, Department.Admissions, IsManager: false, RequiresTwoFactor: false),
        new(SalesManager, Roles.Staff, Department.Sales, IsManager: true, RequiresTwoFactor: false),
        new(SalesConsultant, Roles.Staff, Department.Sales, IsManager: false, RequiresTwoFactor: false),
        new(FollowUpOfficer, Roles.Staff, Department.Sales, IsManager: false, RequiresTwoFactor: false),
        new(UniversityRelationsManager, Roles.Staff, Department.Management, IsManager: true, RequiresTwoFactor: false),
        new(FinanceOfficer, Roles.Staff, Department.Finance, IsManager: false, RequiresTwoFactor: true),
        new(Marketing, Roles.Staff, Department.Marketing, IsManager: false, RequiresTwoFactor: false),
        new(Hospitality, Roles.Staff, Department.Management, IsManager: false, RequiresTwoFactor: false),
        new(Employee, Roles.Staff, Department.Management, IsManager: false, RequiresTwoFactor: false),
    ];

    private static readonly Dictionary<string, Info> ByName = Table.ToDictionary(p => p.Name);

    public static IReadOnlyList<Info> All => Table;

    public static Info? Find(string? name) => name is not null && ByName.TryGetValue(name, out var info) ? info : null;

    public static bool IsManager(string? name) => Find(name)?.IsManager ?? false;

    public static bool RequiresTwoFactor(string? name) => Find(name)?.RequiresTwoFactor ?? false;
}

/// <summary>
/// What a position may do, kept apart from seeing (R11-02: view, edit, approve and export are separate).
/// Checked by the API on every request; the app only uses them to hide what would be refused.
/// </summary>
public static class Permissions
{
    /// <summary>Create and manage company and agent accounts (CEO and deputy).</summary>
    public const string ManageUsers = "users.manage";

    /// <summary>Accounts of managers and management: only the CEO changes them (R11-01).</summary>
    public const string ManageManagerAccounts = "users.manage_managers";

    /// <summary>Add agents (R03-01: CEO, deputy, the market managers and the admissions manager).</summary>
    public const string CreateAgents = "agents.create";

    /// <summary>Change an agent's details, suspend and reactivate them: the same people who add agents (R03-01).</summary>
    public const string ManageAgents = "agents.manage";

    /// <summary>
    /// Add a registration by hand, change a student's installment plan and record a payment on it: admissions, agent
    /// affairs and finance. Changing or removing the registration itself is <see cref="EditRegistered"/> (R01-04).
    /// </summary>
    public const string ManageEnrollments = "enrollments.manage";

    /// <summary>Download tables as files. Seeing a table doesn't allow exporting it (R11-04).</summary>
    public const string Export = "data.export";

    /// <summary>Read the activity log (R10-03).</summary>
    public const string ViewAudit = "audit.view";

    /// <summary>Move applications through their stages and upload the university's letters (R01-02).</summary>
    public const string ProcessAdmissions = "admissions.process";

    /// <summary>Change or cancel an application after registration (R01-04: the deputy, and the CEO).</summary>
    public const string EditRegistered = "applications.edit_registered";

    /// <summary>Change a passport already on file, after checking it by hand (R01-01).</summary>
    public const string ChangePassport = "students.change_passport";

    /// <summary>See who is responsible for a student found by passport (R01-01: only those allowed).</summary>
    public const string SeeStudentOwner = "students.see_owner";

    /// <summary>
    /// See the students who came directly, with no agent. They belong to sales: a consultant sees those they are
    /// responsible for, the sales manager and the management all of them; admissions and finance too, for their
    /// applications and payments.
    /// </summary>
    public const string SeeDirectStudents = "students.direct";

    /// <summary>Choose the employee responsible for a student: the managers, for the students they see.</summary>
    public const string AssignStudents = "students.assign";

    /// <summary>
    /// Open a file for a new student and change the details of the students they see (R01-02: the authorized create
    /// the file; R11-02: seeing isn't editing): the managers and admissions. Without it, the employee responsible for
    /// a student changes theirs, and whoever works inquiries (<see cref="ManageLeads"/>) opens the file of a student
    /// who came to them.
    /// </summary>
    public const string EditStudents = "students.edit";

    /// <summary>
    /// Keep the fees catalog: universities with their protection days and logos, programs and their fees, and the
    /// Excel import. The prices agents and students are quoted come from it.
    /// </summary>
    public const string ManagePrograms = "programs.manage";

    /// <summary>Ask to move an agent's account to another employee (R03-04: the department manager).</summary>
    public const string TransferAgents = "agents.transfer";

    /// <summary>Review account transfers and move agents between markets (R03-04: the deputy, and the CEO).</summary>
    public const string ApproveAgentTransfers = "agents.approve_transfer";

    /// <summary>Bring in the old Excel files (CEO and deputy): a one-off move of the company's records.</summary>
    public const string ImportData = "data.import";

    /// <summary>
    /// Partners and their agreement versions: terms, commission and conditions (R04-02, R04-03). Commission rates are
    /// management and finance data, so seeing them comes with this permission only.
    /// </summary>
    public const string ManageAgreements = "agreements.manage";

    /// <summary>Choose the route an application goes through (R04-01: the CEO alone).</summary>
    public const string ChooseRoute = "applications.route";

    /// <summary>
    /// Everest's commission from partners: amounts, conditions met, invoices, collections and opening review claims
    /// (R05-01, R05-03). Finance enters; it never confirms or settles.
    /// </summary>
    public const string ManageCommissions = "commissions.manage";

    /// <summary>Confirm Everest's commission and decide review claims (R05-01, R05-04: the deputy and the CEO).</summary>
    public const string ReviewCommissions = "commissions.review";

    /// <summary>Approve paying agents their commissions (R05-01: the CEO alone, after accounting asks).</summary>
    public const string ApprovePayouts = "payouts.approve";

    /// <summary>Inquiries and price offers (R02-01, R02-02). A consultant sees only their own inquiries.</summary>
    public const string ManageLeads = "leads.manage";

    /// <summary>See and reassign every consultant's inquiries (the sales manager, the deputy and the CEO).</summary>
    public const string SeeAllLeads = "leads.all";

    /// <summary>Approve offers below the minimum, cashback and exceptions, and set programs' minimum price (R02-02).</summary>
    public const string ApproveOffers = "offers.approve";

    /// <summary>Opens the management dashboard and the daily reports, profit included (R12-01..03).</summary>
    public const string ViewReports = "reports.view";

    /// <summary>Sets seasons and targets, the alert thresholds, and makes a report by hand.</summary>
    public const string ManageReports = "reports.manage";

    /// <summary>The treasury: locations, balances, movements and counts (R07). Finance, the deputy and the CEO.</summary>
    public const string ViewTreasury = "treasury.view";

    /// <summary>Enter money movements (R07-01: the finance officer, and the deputy and CEO). Never back-dated.</summary>
    public const string RecordCash = "treasury.record";

    /// <summary>
    /// Supervise the treasury (R07-01, R07-05: the deputy and the CEO): open locations, enter back-dated movements,
    /// reverse, approve personal funding, resolve count differences and close the books.
    /// </summary>
    public const string SuperviseTreasury = "treasury.supervise";

    /// <summary>Reopen closed books and set the approved monthly spending (R07-01, R08-03: the CEO alone).</summary>
    public const string GovernTreasury = "treasury.govern";

    /// <summary>The founder's own account with the company (R08-03): the CEO alone, and never given to anyone else.</summary>
    public const string FounderAccount = "founder.account";

    /// <summary>
    /// Payroll (R09-02, R09-03): pay contracts, the month's items, closing the month and payslips. Salaries are for the
    /// management only: the deputy and the CEO.
    /// </summary>
    public const string ManagePayroll = "payroll.manage";

    /// <summary>Approve what has a financial effect on pay: contracts, items and adjustments (the CEO alone).</summary>
    public const string ApprovePayroll = "payroll.approve";

    /// <summary>See the grant stock, its sales and their result (R06-04).</summary>
    public const string ViewGrants = "grants.view";

    /// <summary>Enter grants and their terms, track issuance, swaps and returns (R06-01, R06-03: finance, the deputy and the CEO).</summary>
    public const string ManageGrants = "grants.manage";

    /// <summary>Sell a grant at a price within the seller's authority (R06-02: sales and the market managers).</summary>
    public const string SellGrants = "grants.sell";

    /// <summary>Approve in writing, ahead of it, a sale at or under a grant's capital (R06-02: the CEO or the deputy).</summary>
    public const string ApproveGrantLoss = "grants.approve-loss";

    /// <summary>Set a grant's capital (R06-02: the CEO alone).</summary>
    public const string ValueGrants = "grants.value";

    /// <summary>
    /// Enter and follow a student's services (visa, flight, translation, residence, confirmation, help during the studies)
    /// and the original documents held for them (R02-03: follow-up, hospitality, admissions, the deputy and the CEO).
    /// </summary>
    public const string ManageServices = "services.manage";

    /// <summary>
    /// Split how an installment is covered: the student's part, the cashback and Everest's advance, which becomes the
    /// student's debt (R02-04: finance, the deputy and the CEO).
    /// </summary>
    public const string ManageFunding = "funding.manage";

    /// <summary>
    /// Give a task to someone else, or to a department for anyone in it to take: the CEO, the deputy and the managers.
    /// Everyone else only writes tasks for themselves.
    /// </summary>
    public const string AssignTasks = "tasks.assign";

    /// <summary>
    /// Start an employee's departure (R09-04): the deputy and the CEO, and whoever they give it to, such as an HR
    /// employee. It opens the file only; the decision on the account, the assets and closing stay with the management.
    /// </summary>
    public const string OpenDepartures = "departures.open";

    /// <summary>
    /// Permissions that only work inside a page another one opens. Whoever is given the first gets the second with it.
    /// Every position that holds the first holds the second too.
    /// </summary>
    private static readonly Dictionary<string, string> Bases = new()
    {
        [ManageManagerAccounts] = ManageUsers,
        [ReviewCommissions] = ManageCommissions,
        [SeeAllLeads] = ManageLeads,
        [ApproveOffers] = ManageLeads,
        [ManageReports] = ViewReports,
        [RecordCash] = ViewTreasury,
        [SuperviseTreasury] = ViewTreasury,
        [GovernTreasury] = ViewTreasury,
        [FounderAccount] = ViewTreasury,
        // Whoever approves a payout chooses the safe it's paid from.
        [ApprovePayouts] = ViewTreasury,
        [ApprovePayroll] = ManagePayroll,
        [ManageGrants] = ViewGrants,
        [SellGrants] = ViewGrants,
        [ApproveGrantLoss] = ViewGrants,
        [ValueGrants] = ViewGrants,
    };

    /// <summary>The permission <paramref name="permission"/> doesn't work without, if any.</summary>
    public static string? BaseOf(string permission) => Bases.GetValueOrDefault(permission);

    /// <summary>
    /// What this position can give an employee on top of their own: a manager gives what their position holds.
    /// </summary>
    public static IReadOnlyList<string> GrantableBy(string? position) =>
        Positions.IsManager(position) ? For(position).Where(p => p != FounderAccount).ToList() : [];

    private static readonly Dictionary<string, string[]> ByPosition = new()
    {
        [Positions.Ceo] =
        [
            ManageUsers, ManageManagerAccounts, CreateAgents, ManageAgents, Export, ViewAudit,
            ProcessAdmissions, EditRegistered, ManageEnrollments, ChangePassport, SeeStudentOwner, TransferAgents, ApproveAgentTransfers, ImportData,
            ManageAgreements, ChooseRoute, ManageCommissions, ReviewCommissions, ApprovePayouts,
            ManageLeads, SeeAllLeads, ApproveOffers, ViewReports, ManageReports,
            ViewTreasury, RecordCash, SuperviseTreasury, GovernTreasury, FounderAccount,
            ManagePayroll, ApprovePayroll,
            ViewGrants, ManageGrants, SellGrants, ApproveGrantLoss, ValueGrants,
            ManageServices, ManageFunding, AssignTasks, SeeDirectStudents, AssignStudents, EditStudents, ManagePrograms, OpenDepartures,
        ],
        [Positions.Deputy] =
        [
            ManageUsers, CreateAgents, ManageAgents, Export, ViewAudit, ProcessAdmissions, EditRegistered, ManageEnrollments,
            ChangePassport, SeeStudentOwner,
            TransferAgents, ApproveAgentTransfers, ImportData, ManageAgreements, ManageCommissions, ReviewCommissions,
            ManageLeads, SeeAllLeads, ApproveOffers, ViewReports,
            ViewTreasury, RecordCash, SuperviseTreasury,
            ManagePayroll,
            ViewGrants, ManageGrants, SellGrants, ApproveGrantLoss,
            ManageServices, ManageFunding, AssignTasks, SeeDirectStudents, AssignStudents, EditStudents, ManagePrograms, OpenDepartures,
        ],
        [Positions.MarketManager] =
        [
            CreateAgents, ManageAgents, ManageEnrollments, Export, SeeStudentOwner, TransferAgents, ViewGrants, SellGrants, AssignTasks,
            AssignStudents, EditStudents,
        ],
        [Positions.AdmissionsManager] =
        [
            CreateAgents, ManageAgents, Export, ProcessAdmissions, ManageEnrollments, ChangePassport, SeeStudentOwner, ManageServices, AssignTasks,
            SeeDirectStudents, AssignStudents, EditStudents, ManagePrograms,
        ],
        [Positions.FollowUpOfficer] = [ManageServices],
        [Positions.Hospitality] = [ManageServices],
        [Positions.AdmissionsOfficer] = [ProcessAdmissions, ChangePassport, ManageEnrollments, SeeDirectStudents, EditStudents],
        [Positions.SalesManager] =
        [
            Export, ManageLeads, SeeAllLeads, ApproveOffers, ViewGrants, SellGrants, AssignTasks, SeeDirectStudents, AssignStudents, EditStudents,
        ],
        [Positions.SalesConsultant] = [ManageLeads],
        [Positions.UniversityRelationsManager] = [Export, ManageAgreements, AssignTasks, ManagePrograms],
        [Positions.FinanceOfficer] = [ManageAgreements, ManageCommissions, ManageEnrollments, ViewTreasury, RecordCash, ViewGrants, ManageGrants, ManageFunding, SeeDirectStudents],
    };

    public static IReadOnlyList<string> For(string? position) =>
        position is not null && ByPosition.TryGetValue(position, out var permissions) ? permissions : [];

    public static bool Has(string? position, string permission) => For(position).Contains(permission);

    /// <summary>Every position that holds <paramref name="permission"/>.</summary>
    public static string[] PositionsWith(string permission) =>
        ByPosition.Where(p => p.Value.Contains(permission)).Select(p => p.Key).ToArray();
}
