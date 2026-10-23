-- 006_seed_reference_data.sql
-- Reference data: Lahore areas, service categories, skills, and which skills belong to which category.
-- Run ONCE after 005. Never edit after it has been run.

INSERT INTO Areas (name, latitude, longitude) VALUES
 (N'Johar Town',        31.469700, 74.272800),
 (N'Gulberg',           31.518000, 74.351000),
 (N'DHA',               31.475000, 74.405000),
 (N'Model Town',        31.483300, 74.316700),
 (N'Bahria Town',       31.366000, 74.188000),
 (N'Wapda Town',        31.438000, 74.267000),
 (N'Iqbal Town',        31.513000, 74.287000),
 (N'Samanabad',         31.532000, 74.295000),
 (N'Garden Town',       31.503000, 74.322000),
 (N'Faisal Town',       31.489000, 74.303000),
 (N'Lahore Cantt',      31.520000, 74.370000),
 (N'Mall Road',         31.558000, 74.329000),
 (N'Anarkali',          31.565000, 74.312000),
 (N'Shadman',           31.540000, 74.330000),
 (N'Township',          31.450000, 74.305000),
 (N'Valencia Town',     31.440000, 74.244000),
 (N'Muslim Town',       31.525000, 74.330000),
 (N'Cavalry Ground',    31.506000, 74.366000),
 (N'Sabzazar',          31.489000, 74.269000),
 (N'Gulshan-e-Ravi',    31.540000, 74.290000),
 (N'UET Lahore',        31.579000, 74.357000);
GO

INSERT INTO ServiceCategories (name, slug) VALUES
 (N'Electrician',               'electrician'),
 (N'Plumber',                   'plumber'),
 (N'AC & Appliance Technician', 'ac-appliance-technician'),
 (N'Carpenter',                 'carpenter'),
 (N'Mechanic',                  'mechanic'),
 (N'Computer Repair',           'computer-repair'),
 (N'Tutor',                     'tutor'),
 (N'Designer',                  'designer'),
 (N'Tiler',                     'tiler'),
 (N'Painter',                   'painter');
GO

INSERT INTO Skills (name, slug) VALUES
 (N'House Wiring',              'house-wiring'),
 (N'Inverter Installation',     'inverter-installation'),
 (N'UPS Installation',          'ups-installation'),
 (N'Circuit Breaker Repair',    'circuit-breaker-repair'),
 (N'Lighting Installation',     'lighting-installation'),
 (N'Pipe Repair',               'pipe-repair'),
 (N'Leak Detection',            'leak-detection'),
 (N'Bathroom Fitting',          'bathroom-fitting'),
 (N'Water Tank Installation',   'water-tank-installation'),
 (N'Geyser Installation',       'geyser-installation'),
 (N'AC Repair',                 'ac-repair'),
 (N'Inverter AC Repair',        'inverter-ac-repair'),
 (N'AC Installation',           'ac-installation'),
 (N'Refrigerator Repair',       'refrigerator-repair'),
 (N'Washing Machine Repair',    'washing-machine-repair'),
 (N'Microwave Repair',          'microwave-repair'),
 (N'Furniture Making',          'furniture-making'),
 (N'Door Installation',         'door-installation'),
 (N'Cabinet Making',            'cabinet-making'),
 (N'Wood Polishing',            'wood-polishing'),
 (N'Engine Repair',             'engine-repair'),
 (N'Brake Service',             'brake-service'),
 (N'Oil Change',                'oil-change'),
 (N'Car AC Repair',             'car-ac-repair'),
 (N'Laptop Repair',             'laptop-repair'),
 (N'PC Assembly',               'pc-assembly'),
 (N'Software Installation',     'software-installation'),
 (N'Data Recovery',             'data-recovery'),
 (N'Network Setup',             'network-setup'),
 (N'Math Tutoring',             'math-tutoring'),
 (N'Physics Tutoring',          'physics-tutoring'),
 (N'Programming Tutoring',      'programming-tutoring'),
 (N'English Tutoring',          'english-tutoring'),
 (N'Graphic Design',            'graphic-design'),
 (N'Logo Design',               'logo-design'),
 (N'UI/UX Design',              'ui-ux-design'),
 (N'Floor Tiling',              'floor-tiling'),
 (N'Wall Tiling',               'wall-tiling'),
 (N'Grout Repair',              'grout-repair'),
 (N'Interior Painting',         'interior-painting'),
 (N'Exterior Painting',         'exterior-painting'),
 (N'Wall Putty',                'wall-putty');
GO

INSERT INTO CategorySkills (category_id, skill_id)
SELECT c.category_id, s.skill_id
FROM (VALUES
 ('electrician','house-wiring'), ('electrician','inverter-installation'), ('electrician','ups-installation'),
 ('electrician','circuit-breaker-repair'), ('electrician','lighting-installation'),
 ('plumber','pipe-repair'), ('plumber','leak-detection'), ('plumber','bathroom-fitting'),
 ('plumber','water-tank-installation'), ('plumber','geyser-installation'),
 ('ac-appliance-technician','ac-repair'), ('ac-appliance-technician','inverter-ac-repair'),
 ('ac-appliance-technician','ac-installation'), ('ac-appliance-technician','refrigerator-repair'),
 ('ac-appliance-technician','washing-machine-repair'), ('ac-appliance-technician','microwave-repair'),
 ('carpenter','furniture-making'), ('carpenter','door-installation'),
 ('carpenter','cabinet-making'), ('carpenter','wood-polishing'),
 ('mechanic','engine-repair'), ('mechanic','brake-service'), ('mechanic','oil-change'), ('mechanic','car-ac-repair'),
 ('computer-repair','laptop-repair'), ('computer-repair','pc-assembly'), ('computer-repair','software-installation'),
 ('computer-repair','data-recovery'), ('computer-repair','network-setup'),
 ('tutor','math-tutoring'), ('tutor','physics-tutoring'), ('tutor','programming-tutoring'), ('tutor','english-tutoring'),
 ('designer','graphic-design'), ('designer','logo-design'), ('designer','ui-ux-design'),
 ('tiler','floor-tiling'), ('tiler','wall-tiling'), ('tiler','grout-repair'),
 ('painter','interior-painting'), ('painter','exterior-painting'), ('painter','wall-putty')
) AS v (category_slug, skill_slug)
JOIN ServiceCategories c ON c.slug = v.category_slug
JOIN Skills s            ON s.slug = v.skill_slug;
GO

-- Record only if every seed table holds exactly the expected rows.
IF (SELECT COUNT(*) FROM Areas)           = 21
   AND (SELECT COUNT(*) FROM ServiceCategories) = 10
   AND (SELECT COUNT(*) FROM Skills)            = 42
   AND (SELECT COUNT(*) FROM CategorySkills)    = 42
    INSERT INTO SchemaScripts (ScriptName) VALUES ('006_seed_reference_data.sql');
ELSE
    RAISERROR(N'006_seed_reference_data.sql did NOT complete. It was NOT recorded in SchemaScripts. Clear the seed tables and run it again.', 16, 1);
GO
