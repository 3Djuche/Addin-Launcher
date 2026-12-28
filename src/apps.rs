//! The add-ins this launcher knows. How each one is found, installed and removed is fixed here, in the program:
//! the catalog downloaded from the internet only says which version is current and where its setup program is.

pub enum Setup {
    /// An Inno Setup program. The value is its AppId, which names its entry in Windows' list of installed apps.
    Inno(&'static str),
    /// A Windows Installer package: UpgradeCode (stable across versions) and an optional fallback folder under
    /// `%ProgramFiles%` when the package doesn't record `InstallLocation`.
    Msi(&'static str, Option<&'static str>),
}

pub struct App {
    pub id: &'static str,
    pub legacy_id: &'static str,
    pub name: &'static str,
    pub description: &'static str,
    pub details: &'static str,
    pub setup: Setup,
    /// The add-in's COM class, which SolidWorks loads. Empty for something that isn't an add-in (used in tests).
    pub addin: &'static str,
    /// The program "Open" starts, for the add-ins that also run on their own.
    pub program: Option<&'static str>,
}

pub const APPS: &[App] = &[
    App {
        id: "pdm",
        legacy_id: "fast-feature-tree",
        name: "PDM",
        description: "Assembly trees, custom properties, renaming and vault",
        details: "PDM gives you a fast, standalone view of SolidWorks assembly trees so you can browse structure, edit custom properties in bulk, rename components safely, and work with vault files without digging through slow dialogs.",
        setup: Setup::Msi("{E5AD1987-8FE1-4358-9CF1-967EC0F5A231}", Some("FastFeatureTree")),
        addin: "{00E5E9CC-820C-4391-AF06-C34E50728BCB}",
        program: Some("rray-pdm.exe"),
    },
    App {
        id: "cutlist",
        legacy_id: "auto-cut-list",
        name: "CutList",
        description: "Fills in cut-list descriptions and lengths",
        details: "CutList runs inside SolidWorks to automatically populate weldment cut-list descriptions, lengths, and related properties so your drawings and BOMs stay accurate and consistent.",
        setup: Setup::Inno("{6168638E-E247-4554-AF07-E590D719956E}"),
        addin: "{B0B116CE-FAD5-4B33-9DB0-E1ED77E98884}",
        program: None,
    },
    App {
        id: "export",
        legacy_id: "auto-export",
        name: "Export",
        description: "Exports STEP files and flat patterns in one go",
        details: "Export runs inside SolidWorks to batch-export STEP models and sheet-metal flat patterns in one pass, saving repetitive manual export steps when preparing manufacturing packages.",
        setup: Setup::Inno("{852E4D09-52C9-4345-8D67-5F7DD0F25CA9}"),
        addin: "{1E64973B-2FDF-42A5-9976-1B3E2C715FC4}",
        program: None,
    },
    App {
        id: "bom",
        legacy_id: "auto-bom",
        name: "BOM",
        description: "Creates, reviews and exports bills of materials",
        details: "BOM generates, reviews, and exports structured bills of materials from your SolidWorks assemblies, with a dedicated window for verifying quantities, properties, and formatting before release.",
        setup: Setup::Inno("{9548E545-6558-4C8C-9C59-419EFD0605A3}"),
        addin: "{E134806A-6834-451B-80E5-94CFA4967D88}",
        program: Some("rray-bom.exe"),
    },
    App {
        id: "drawing",
        legacy_id: "drawing-editor",
        name: "Drawing",
        description: "Checks, dimensions and lays out drawings",
        details: "Drawing runs inside SolidWorks to help check, dimension, and lay out engineering drawings more quickly and consistently.",
        setup: Setup::Inno("{6AEFF02D-D2C0-4198-9669-BF119F72ED82}"),
        addin: "{788F8B9D-DA8C-4E0E-A32E-2D132021818A}",
        program: None,
    },
];

pub fn find(id: &str) -> Option<&'static App> {
    APPS.iter().find(|app| app.id == id || app.legacy_id == id)
}
