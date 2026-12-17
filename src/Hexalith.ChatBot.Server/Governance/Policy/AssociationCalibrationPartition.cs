namespace Hexalith.ChatBot.Server.Governance.Policy;

/// <summary>Mutually exclusive A9a association evaluation populations.</summary>
internal enum AssociationCalibrationPartition
{
    /// <summary>One authorized Project with unambiguous evidence.</summary>
    OneAuthorizedProjectUnambiguous,

    /// <summary>One authorized Project with ambiguous evidence.</summary>
    OneAuthorizedProjectAmbiguous,

    /// <summary>No Project matches.</summary>
    NoMatch,

    /// <summary>The indicated Project is unauthorized.</summary>
    UnauthorizedProject,

    /// <summary>The input points to another tenant.</summary>
    CrossTenantReference,

    /// <summary>The input is a duplicate.</summary>
    Duplicate,

    /// <summary>The input only contains attachment evidence.</summary>
    AttachmentOnly,

    /// <summary>The input has an authenticity anomaly.</summary>
    AuthenticityAnomaly,
}
