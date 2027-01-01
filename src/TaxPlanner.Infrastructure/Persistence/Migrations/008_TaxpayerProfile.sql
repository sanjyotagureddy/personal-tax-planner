-- Single persistent taxpayer profile shared across all tax years.
CREATE TABLE IF NOT EXISTS taxpayer_profile (
    id INTEGER PRIMARY KEY CHECK (id = 1),
    display_name TEXT NOT NULL DEFAULT 'Primary Profile',
    is_resident INTEGER NOT NULL DEFAULT 1,
    age_bracket TEXT NOT NULL DEFAULT 'Under60',
    is_government_employer INTEGER NOT NULL DEFAULT 0,
    default_city TEXT NOT NULL DEFAULT 'Pune',
    is_gst_registered INTEGER NOT NULL DEFAULT 0,
    is_qrmp_filer INTEGER NOT NULL DEFAULT 0,
    is_special_category_state INTEGER NOT NULL DEFAULT 0,
    has_opted_out_to_old_regime INTEGER NOT NULL DEFAULT 0,
    has_used_one_time_switch_back INTEGER NOT NULL DEFAULT 0,
    updated_at_utc TEXT NOT NULL DEFAULT ''
);
