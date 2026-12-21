//! The add-ins this launcher knows. How each one is found, installed and removed is fixed here, in the program:
//! the catalog downloaded from the internet only says which version is current and where its setup program is.

pub enum Setup {
    /// An Inno Setup program. The value is its AppId, which names its entry in Windows' list of installed apps.
    Inno(&'static str),
    /// A Windows Installer package. The value is its UpgradeCode, which stays the same across versions.
    Msi(&'static str),
}

pub struct App {
    pub id: &'static str,
    pub name: &'static str,
    pub description: &'static str,
    pub setup: Setup,
    /// The add-in's COM class, which SolidWorks loads. Empty for something that isn't an add-in (used in tests).
    pub addin: &'static str,
    /// The program "Open" starts, for the add-ins that also run on their own.
    pub program: Option<&'static str>,
}

pub const APPS: &[App] = &[
    App {
        id: "fast-feature-tree",
        name: "Fast Feature Tree",
        description: "Assembly trees, custom properties, renaming and vault",
        setup: Setup::Msi("{E5AD1987-8FE1-4358-9CF1-967EC0F5A231}"),
        addin: "{00E5E9CC-820C-4391-AF06-C34E50728BCB}",
        program: Some("fft-ui.exe"),
    },
    App {
        id: "auto-cut-list",
        name: "Auto Cut List",
        description: "Fills in cut-list descriptions and lengths",
        setup: Setup::Inno("{6168638E-E247-4554-AF07-E590D719956E}"),
        addin: "{B0B116CE-FAD5-4B33-9DB0-E1ED77E98884}",
        program: None,
    },
    App {
        id: "auto-export",
        name: "Auto Export",
        description: "Exports STEP files and flat patterns in one go",
        setup: Setup::Inno("{852E4D09-52C9-4345-8D67-5F7DD0F25CA9}"),
        addin: "{1E64973B-2FDF-42A5-9976-1B3E2C715FC4}",
        program: None,
    },
    App {
        id: "auto-bom",
        name: "Auto BOM",
        description: "Creates, reviews and exports bills of materials",
        setup: Setup::Inno("{9548E545-6558-4C8C-9C59-419EFD0605A3}"),
        addin: "{E134806A-6834-451B-80E5-94CFA4967D88}",
        program: Some("auto-bom-window.exe"),
    },
    App {
        id: "drawing-editor",
        name: "Drawing Editor",
        description: "Checks, dimensions and lays out drawings",
        setup: Setup::Inno("{6AEFF02D-D2C0-4198-9669-BF119F72ED82}"),
        addin: "{788F8B9D-DA8C-4E0E-A32E-2D132021818A}",
        program: None,
    },
];

pub fn find(id: &str) -> Option<&'static App> {
    APPS.iter().find(|app| app.id == id)
}
