\echo people/noindex/old-unseen30
EXPLAIN (ANALYZE, TIMING OFF, SUMMARY ON, COSTS OFF, BUFFERS OFF) WITH page AS (
            (SELECT 0 AS leg, r.id AS record_id, m.id AS member_id, r.name_folded AS sort_name, r.id AS sort_id
             FROM staff_record r
             CROSS JOIN (SELECT (current_date)::date AS today) d
             LEFT JOIN member m ON m.organization_id = (u('A')) AND m.id = r.member_id AND m.erased_at IS NULL
             WHERE r.organization_id = (u('A'))
               AND ((NULL)::uuid IS NULL OR r.id = (NULL))
               AND ((NULL)::uuid IS NULL OR r.member_id = (NULL))
               AND (('')::text = '' OR r.search_folded LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR lower(nx_unaccent(r.email)) LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR m.name_search LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR ((true)::boolean AND lower(nx_unaccent(m.email_normalized)) LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        ))
               AND (NOT (false)::boolean OR NOT (
        (r.leaving_date <= d.today) IS TRUE
        ))
               AND (NOT (false)::boolean OR 
        (r.leaving_date <= d.today) IS TRUE
        )
               AND (NOT (false)::boolean OR 
        (CASE WHEN r.gender = 0 THEN 1 ELSE 0 END
         | CASE WHEN r.birth_date IS NULL THEN 2 ELSE 0 END
         | CASE WHEN r.nationality = '' THEN 4 ELSE 0 END
         | CASE WHEN r.residence = '' THEN 8 ELSE 0 END
         | CASE WHEN r.id_number IS NULL THEN 16 ELSE 0 END
         | CASE WHEN r.qualification = '' THEN 32 ELSE 0 END
         | CASE WHEN r.position = '' THEN 64 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_contract c
                                 WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL) THEN 128 ELSE 0 END
         | CASE WHEN r.start_date IS NULL THEN 256 ELSE 0 END
         | CASE WHEN r.social_insurance = 0 THEN 512 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_pay p
                                 WHERE p.organization_id = (u('A')) AND p.record_id = r.id
                                   AND p.salary IS NOT NULL AND p.effective_date <= d.today) THEN 1024 ELSE 0 END)
         <> 0)
               AND ((0)::int = 0 OR (
        (SELECT c.expiry 
        FROM staff_contract c
        WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL
        ORDER BY c.signing_date DESC, c.expiry DESC NULLS FIRST, c.id DESC
        LIMIT 1
        )
         <= (current_date)::date + (0)::int
                                     AND NOT (
        (r.leaving_date <= d.today) IS TRUE
        )))
               AND (NOT (false)::boolean OR 
        
        (r.leaving_date + make_interval(months => (
             SELECT months FROM staff_retention WHERE organization_id = (u('A')))))::date
         < d.today
        )
               AND 
        ((4)::smallint = 0
         OR ((4)::smallint = 1 AND m.id IS NULL)
         OR ((4)::smallint = 3 AND m.status = 3)
         OR ((4)::smallint = 2 AND m.status <> 3
             AND (m.must_change_password
                  OR GREATEST(m.last_seen_at, (SELECT max(s.last_seen_at) FROM device_session s
                                               WHERE s.organization_id = (u('A')) AND s.member_id = m.id)) IS NULL))
         OR ((4)::smallint IN (4, 5) AND m.status <> 3
             AND NOT EXISTS (SELECT 1 FROM device_session s
                             WHERE s.organization_id = (u('A')) AND s.member_id = m.id AND s.revoked_at IS NULL
                               AND s.idle_expires_at > (now()) AND s.absolute_expires_at > (now()))
             AND date_trunc('milliseconds', GREATEST(m.last_seen_at, (SELECT max(s.last_seen_at) FROM device_session s
                                                                      WHERE s.organization_id = (u('A')) AND s.member_id = m.id)))
                 < date_trunc('milliseconds', (now())::timestamptz)
                   - make_interval(hours => CASE WHEN (4)::smallint = 4 THEN 720 ELSE 2160 END))
         OR ((4)::smallint = 6 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND date_trunc('milliseconds', mr.expires_at) > date_trunc('milliseconds', (now())::timestamptz)
                   AND date_trunc('milliseconds', mr.expires_at) <= date_trunc('milliseconds', (now())::timestamptz) + make_interval(hours => 168)))
         OR ((4)::smallint = 7 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 JOIN organization_role o ON o.organization_id = (u('A')) AND o.id = mr.role_id
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND (mr.expires_at IS NULL OR mr.expires_at > (now())) AND o.priority >= (200))))
        
               AND (COALESCE((NULL)::uuid, (NULL)::uuid) IS NULL OR (r.name_folded, r.id) > (('')::text, COALESCE((NULL)::uuid, (NULL)::uuid)))
             ORDER BY r.name_folded, r.id
             LIMIT (51))
            UNION ALL
            (SELECT 1, NULL::uuid, m.id, m.name_search, m.id
             FROM member m
             WHERE m.organization_id = (u('A')) AND m.erased_at IS NULL AND (true)::boolean
               AND (NULL)::uuid IS NULL
               AND ((NULL)::uuid IS NULL OR m.id = (NULL))
               AND NOT EXISTS (SELECT 1 FROM staff_record x WHERE x.organization_id = (u('A')) AND x.member_id = m.id)
               AND (NOT (false)::boolean OR m.status = 2)
               AND NOT (false)::boolean AND NOT (false)::boolean AND (0)::int = 0
               AND (('')::text = '' OR m.name_search LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR ((true)::boolean AND lower(nx_unaccent(m.email_normalized)) LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        ))
               AND 
        ((4)::smallint = 0
         OR ((4)::smallint = 1 AND m.id IS NULL)
         OR ((4)::smallint = 3 AND m.status = 3)
         OR ((4)::smallint = 2 AND m.status <> 3
             AND (m.must_change_password
                  OR GREATEST(m.last_seen_at, (SELECT max(s.last_seen_at) FROM device_session s
                                               WHERE s.organization_id = (u('A')) AND s.member_id = m.id)) IS NULL))
         OR ((4)::smallint IN (4, 5) AND m.status <> 3
             AND NOT EXISTS (SELECT 1 FROM device_session s
                             WHERE s.organization_id = (u('A')) AND s.member_id = m.id AND s.revoked_at IS NULL
                               AND s.idle_expires_at > (now()) AND s.absolute_expires_at > (now()))
             AND date_trunc('milliseconds', GREATEST(m.last_seen_at, (SELECT max(s.last_seen_at) FROM device_session s
                                                                      WHERE s.organization_id = (u('A')) AND s.member_id = m.id)))
                 < date_trunc('milliseconds', (now())::timestamptz)
                   - make_interval(hours => CASE WHEN (4)::smallint = 4 THEN 720 ELSE 2160 END))
         OR ((4)::smallint = 6 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND date_trunc('milliseconds', mr.expires_at) > date_trunc('milliseconds', (now())::timestamptz)
                   AND date_trunc('milliseconds', mr.expires_at) <= date_trunc('milliseconds', (now())::timestamptz) + make_interval(hours => 168)))
         OR ((4)::smallint = 7 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 JOIN organization_role o ON o.organization_id = (u('A')) AND o.id = mr.role_id
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND (mr.expires_at IS NULL OR mr.expires_at > (now())) AND o.priority >= (200))))
        
               AND (COALESCE((NULL)::uuid, (NULL)::uuid) IS NULL
                    OR CASE WHEN (NULL)::uuid IS NOT NULL THEN (m.name_search, m.id) >= (('')::text, (NULL)::uuid)
                            ELSE (m.name_search, m.id) > (('')::text, (NULL)::uuid) END)
             ORDER BY m.name_search, m.id
             LIMIT (51))
            ORDER BY sort_name, sort_id, leg
            LIMIT (51)
        )
        SELECT p.record_id, p.member_id, COALESCE(r.name, m.display_name), p.sort_name,
               CASE WHEN r.id IS NULL THEN '' ELSE COALESCE(m.display_name, '') END,
               CASE WHEN (true)::boolean THEN COALESCE(m.email_normalized, '') ELSE '' END,
               COALESCE(r.email, ''), COALESCE(r.employee_code, ''), COALESCE(r.position, ''), COALESCE(r.department, ''),
               r.leaving_date,
               
        (SELECT c.expiry 
        FROM staff_contract c
        WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL
        ORDER BY c.signing_date DESC, c.expiry DESC NULLS FIRST, c.id DESC
        LIMIT 1
        )
         AS contract_expiry,
               CASE WHEN r.id IS NULL THEN NULL ELSE 
        (CASE WHEN r.gender = 0 THEN 1 ELSE 0 END
         | CASE WHEN r.birth_date IS NULL THEN 2 ELSE 0 END
         | CASE WHEN r.nationality = '' THEN 4 ELSE 0 END
         | CASE WHEN r.residence = '' THEN 8 ELSE 0 END
         | CASE WHEN r.id_number IS NULL THEN 16 ELSE 0 END
         | CASE WHEN r.qualification = '' THEN 32 ELSE 0 END
         | CASE WHEN r.position = '' THEN 64 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_contract c
                                 WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL) THEN 128 ELSE 0 END
         | CASE WHEN r.start_date IS NULL THEN 256 ELSE 0 END
         | CASE WHEN r.social_insurance = 0 THEN 512 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_pay p
                                 WHERE p.organization_id = (u('A')) AND p.record_id = r.id
                                   AND p.salary IS NOT NULL AND p.effective_date <= d.today) THEN 1024 ELSE 0 END)
         END AS missing,
               m.avatar_object_id
        FROM page p
        CROSS JOIN (SELECT (current_date)::date AS today) d
        LEFT JOIN staff_record r ON r.organization_id = (u('A')) AND r.id = p.record_id
        LEFT JOIN member m ON m.organization_id = (u('A')) AND m.id = p.member_id
        ORDER BY p.sort_name, p.sort_id, p.leg;

\echo people/noindex/old-notyetin
EXPLAIN (ANALYZE, TIMING OFF, SUMMARY ON, COSTS OFF, BUFFERS OFF) WITH page AS (
            (SELECT 0 AS leg, r.id AS record_id, m.id AS member_id, r.name_folded AS sort_name, r.id AS sort_id
             FROM staff_record r
             CROSS JOIN (SELECT (current_date)::date AS today) d
             LEFT JOIN member m ON m.organization_id = (u('A')) AND m.id = r.member_id AND m.erased_at IS NULL
             WHERE r.organization_id = (u('A'))
               AND ((NULL)::uuid IS NULL OR r.id = (NULL))
               AND ((NULL)::uuid IS NULL OR r.member_id = (NULL))
               AND (('')::text = '' OR r.search_folded LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR lower(nx_unaccent(r.email)) LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR m.name_search LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR ((true)::boolean AND lower(nx_unaccent(m.email_normalized)) LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        ))
               AND (NOT (false)::boolean OR NOT (
        (r.leaving_date <= d.today) IS TRUE
        ))
               AND (NOT (false)::boolean OR 
        (r.leaving_date <= d.today) IS TRUE
        )
               AND (NOT (false)::boolean OR 
        (CASE WHEN r.gender = 0 THEN 1 ELSE 0 END
         | CASE WHEN r.birth_date IS NULL THEN 2 ELSE 0 END
         | CASE WHEN r.nationality = '' THEN 4 ELSE 0 END
         | CASE WHEN r.residence = '' THEN 8 ELSE 0 END
         | CASE WHEN r.id_number IS NULL THEN 16 ELSE 0 END
         | CASE WHEN r.qualification = '' THEN 32 ELSE 0 END
         | CASE WHEN r.position = '' THEN 64 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_contract c
                                 WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL) THEN 128 ELSE 0 END
         | CASE WHEN r.start_date IS NULL THEN 256 ELSE 0 END
         | CASE WHEN r.social_insurance = 0 THEN 512 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_pay p
                                 WHERE p.organization_id = (u('A')) AND p.record_id = r.id
                                   AND p.salary IS NOT NULL AND p.effective_date <= d.today) THEN 1024 ELSE 0 END)
         <> 0)
               AND ((0)::int = 0 OR (
        (SELECT c.expiry 
        FROM staff_contract c
        WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL
        ORDER BY c.signing_date DESC, c.expiry DESC NULLS FIRST, c.id DESC
        LIMIT 1
        )
         <= (current_date)::date + (0)::int
                                     AND NOT (
        (r.leaving_date <= d.today) IS TRUE
        )))
               AND (NOT (false)::boolean OR 
        
        (r.leaving_date + make_interval(months => (
             SELECT months FROM staff_retention WHERE organization_id = (u('A')))))::date
         < d.today
        )
               AND 
        ((2)::smallint = 0
         OR ((2)::smallint = 1 AND m.id IS NULL)
         OR ((2)::smallint = 3 AND m.status = 3)
         OR ((2)::smallint = 2 AND m.status <> 3
             AND (m.must_change_password
                  OR GREATEST(m.last_seen_at, (SELECT max(s.last_seen_at) FROM device_session s
                                               WHERE s.organization_id = (u('A')) AND s.member_id = m.id)) IS NULL))
         OR ((2)::smallint IN (4, 5) AND m.status <> 3
             AND NOT EXISTS (SELECT 1 FROM device_session s
                             WHERE s.organization_id = (u('A')) AND s.member_id = m.id AND s.revoked_at IS NULL
                               AND s.idle_expires_at > (now()) AND s.absolute_expires_at > (now()))
             AND date_trunc('milliseconds', GREATEST(m.last_seen_at, (SELECT max(s.last_seen_at) FROM device_session s
                                                                      WHERE s.organization_id = (u('A')) AND s.member_id = m.id)))
                 < date_trunc('milliseconds', (now())::timestamptz)
                   - make_interval(hours => CASE WHEN (2)::smallint = 4 THEN 720 ELSE 2160 END))
         OR ((2)::smallint = 6 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND date_trunc('milliseconds', mr.expires_at) > date_trunc('milliseconds', (now())::timestamptz)
                   AND date_trunc('milliseconds', mr.expires_at) <= date_trunc('milliseconds', (now())::timestamptz) + make_interval(hours => 168)))
         OR ((2)::smallint = 7 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 JOIN organization_role o ON o.organization_id = (u('A')) AND o.id = mr.role_id
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND (mr.expires_at IS NULL OR mr.expires_at > (now())) AND o.priority >= (200))))
        
               AND (COALESCE((NULL)::uuid, (NULL)::uuid) IS NULL OR (r.name_folded, r.id) > (('')::text, COALESCE((NULL)::uuid, (NULL)::uuid)))
             ORDER BY r.name_folded, r.id
             LIMIT (51))
            UNION ALL
            (SELECT 1, NULL::uuid, m.id, m.name_search, m.id
             FROM member m
             WHERE m.organization_id = (u('A')) AND m.erased_at IS NULL AND (true)::boolean
               AND (NULL)::uuid IS NULL
               AND ((NULL)::uuid IS NULL OR m.id = (NULL))
               AND NOT EXISTS (SELECT 1 FROM staff_record x WHERE x.organization_id = (u('A')) AND x.member_id = m.id)
               AND (NOT (false)::boolean OR m.status = 2)
               AND NOT (false)::boolean AND NOT (false)::boolean AND (0)::int = 0
               AND (('')::text = '' OR m.name_search LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR ((true)::boolean AND lower(nx_unaccent(m.email_normalized)) LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        ))
               AND 
        ((2)::smallint = 0
         OR ((2)::smallint = 1 AND m.id IS NULL)
         OR ((2)::smallint = 3 AND m.status = 3)
         OR ((2)::smallint = 2 AND m.status <> 3
             AND (m.must_change_password
                  OR GREATEST(m.last_seen_at, (SELECT max(s.last_seen_at) FROM device_session s
                                               WHERE s.organization_id = (u('A')) AND s.member_id = m.id)) IS NULL))
         OR ((2)::smallint IN (4, 5) AND m.status <> 3
             AND NOT EXISTS (SELECT 1 FROM device_session s
                             WHERE s.organization_id = (u('A')) AND s.member_id = m.id AND s.revoked_at IS NULL
                               AND s.idle_expires_at > (now()) AND s.absolute_expires_at > (now()))
             AND date_trunc('milliseconds', GREATEST(m.last_seen_at, (SELECT max(s.last_seen_at) FROM device_session s
                                                                      WHERE s.organization_id = (u('A')) AND s.member_id = m.id)))
                 < date_trunc('milliseconds', (now())::timestamptz)
                   - make_interval(hours => CASE WHEN (2)::smallint = 4 THEN 720 ELSE 2160 END))
         OR ((2)::smallint = 6 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND date_trunc('milliseconds', mr.expires_at) > date_trunc('milliseconds', (now())::timestamptz)
                   AND date_trunc('milliseconds', mr.expires_at) <= date_trunc('milliseconds', (now())::timestamptz) + make_interval(hours => 168)))
         OR ((2)::smallint = 7 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 JOIN organization_role o ON o.organization_id = (u('A')) AND o.id = mr.role_id
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND (mr.expires_at IS NULL OR mr.expires_at > (now())) AND o.priority >= (200))))
        
               AND (COALESCE((NULL)::uuid, (NULL)::uuid) IS NULL
                    OR CASE WHEN (NULL)::uuid IS NOT NULL THEN (m.name_search, m.id) >= (('')::text, (NULL)::uuid)
                            ELSE (m.name_search, m.id) > (('')::text, (NULL)::uuid) END)
             ORDER BY m.name_search, m.id
             LIMIT (51))
            ORDER BY sort_name, sort_id, leg
            LIMIT (51)
        )
        SELECT p.record_id, p.member_id, COALESCE(r.name, m.display_name), p.sort_name,
               CASE WHEN r.id IS NULL THEN '' ELSE COALESCE(m.display_name, '') END,
               CASE WHEN (true)::boolean THEN COALESCE(m.email_normalized, '') ELSE '' END,
               COALESCE(r.email, ''), COALESCE(r.employee_code, ''), COALESCE(r.position, ''), COALESCE(r.department, ''),
               r.leaving_date,
               
        (SELECT c.expiry 
        FROM staff_contract c
        WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL
        ORDER BY c.signing_date DESC, c.expiry DESC NULLS FIRST, c.id DESC
        LIMIT 1
        )
         AS contract_expiry,
               CASE WHEN r.id IS NULL THEN NULL ELSE 
        (CASE WHEN r.gender = 0 THEN 1 ELSE 0 END
         | CASE WHEN r.birth_date IS NULL THEN 2 ELSE 0 END
         | CASE WHEN r.nationality = '' THEN 4 ELSE 0 END
         | CASE WHEN r.residence = '' THEN 8 ELSE 0 END
         | CASE WHEN r.id_number IS NULL THEN 16 ELSE 0 END
         | CASE WHEN r.qualification = '' THEN 32 ELSE 0 END
         | CASE WHEN r.position = '' THEN 64 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_contract c
                                 WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL) THEN 128 ELSE 0 END
         | CASE WHEN r.start_date IS NULL THEN 256 ELSE 0 END
         | CASE WHEN r.social_insurance = 0 THEN 512 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_pay p
                                 WHERE p.organization_id = (u('A')) AND p.record_id = r.id
                                   AND p.salary IS NOT NULL AND p.effective_date <= d.today) THEN 1024 ELSE 0 END)
         END AS missing,
               m.avatar_object_id
        FROM page p
        CROSS JOIN (SELECT (current_date)::date AS today) d
        LEFT JOIN staff_record r ON r.organization_id = (u('A')) AND r.id = p.record_id
        LEFT JOIN member m ON m.organization_id = (u('A')) AND m.id = p.member_id
        ORDER BY p.sort_name, p.sort_id, p.leg;

\echo people/noindex/old-elevated
EXPLAIN (ANALYZE, TIMING OFF, SUMMARY ON, COSTS OFF, BUFFERS OFF) WITH page AS (
            (SELECT 0 AS leg, r.id AS record_id, m.id AS member_id, r.name_folded AS sort_name, r.id AS sort_id
             FROM staff_record r
             CROSS JOIN (SELECT (current_date)::date AS today) d
             LEFT JOIN member m ON m.organization_id = (u('A')) AND m.id = r.member_id AND m.erased_at IS NULL
             WHERE r.organization_id = (u('A'))
               AND ((NULL)::uuid IS NULL OR r.id = (NULL))
               AND ((NULL)::uuid IS NULL OR r.member_id = (NULL))
               AND (('')::text = '' OR r.search_folded LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR lower(nx_unaccent(r.email)) LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR m.name_search LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR ((true)::boolean AND lower(nx_unaccent(m.email_normalized)) LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        ))
               AND (NOT (false)::boolean OR NOT (
        (r.leaving_date <= d.today) IS TRUE
        ))
               AND (NOT (false)::boolean OR 
        (r.leaving_date <= d.today) IS TRUE
        )
               AND (NOT (false)::boolean OR 
        (CASE WHEN r.gender = 0 THEN 1 ELSE 0 END
         | CASE WHEN r.birth_date IS NULL THEN 2 ELSE 0 END
         | CASE WHEN r.nationality = '' THEN 4 ELSE 0 END
         | CASE WHEN r.residence = '' THEN 8 ELSE 0 END
         | CASE WHEN r.id_number IS NULL THEN 16 ELSE 0 END
         | CASE WHEN r.qualification = '' THEN 32 ELSE 0 END
         | CASE WHEN r.position = '' THEN 64 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_contract c
                                 WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL) THEN 128 ELSE 0 END
         | CASE WHEN r.start_date IS NULL THEN 256 ELSE 0 END
         | CASE WHEN r.social_insurance = 0 THEN 512 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_pay p
                                 WHERE p.organization_id = (u('A')) AND p.record_id = r.id
                                   AND p.salary IS NOT NULL AND p.effective_date <= d.today) THEN 1024 ELSE 0 END)
         <> 0)
               AND ((0)::int = 0 OR (
        (SELECT c.expiry 
        FROM staff_contract c
        WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL
        ORDER BY c.signing_date DESC, c.expiry DESC NULLS FIRST, c.id DESC
        LIMIT 1
        )
         <= (current_date)::date + (0)::int
                                     AND NOT (
        (r.leaving_date <= d.today) IS TRUE
        )))
               AND (NOT (false)::boolean OR 
        
        (r.leaving_date + make_interval(months => (
             SELECT months FROM staff_retention WHERE organization_id = (u('A')))))::date
         < d.today
        )
               AND 
        ((7)::smallint = 0
         OR ((7)::smallint = 1 AND m.id IS NULL)
         OR ((7)::smallint = 3 AND m.status = 3)
         OR ((7)::smallint = 2 AND m.status <> 3
             AND (m.must_change_password
                  OR GREATEST(m.last_seen_at, (SELECT max(s.last_seen_at) FROM device_session s
                                               WHERE s.organization_id = (u('A')) AND s.member_id = m.id)) IS NULL))
         OR ((7)::smallint IN (4, 5) AND m.status <> 3
             AND NOT EXISTS (SELECT 1 FROM device_session s
                             WHERE s.organization_id = (u('A')) AND s.member_id = m.id AND s.revoked_at IS NULL
                               AND s.idle_expires_at > (now()) AND s.absolute_expires_at > (now()))
             AND date_trunc('milliseconds', GREATEST(m.last_seen_at, (SELECT max(s.last_seen_at) FROM device_session s
                                                                      WHERE s.organization_id = (u('A')) AND s.member_id = m.id)))
                 < date_trunc('milliseconds', (now())::timestamptz)
                   - make_interval(hours => CASE WHEN (7)::smallint = 4 THEN 720 ELSE 2160 END))
         OR ((7)::smallint = 6 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND date_trunc('milliseconds', mr.expires_at) > date_trunc('milliseconds', (now())::timestamptz)
                   AND date_trunc('milliseconds', mr.expires_at) <= date_trunc('milliseconds', (now())::timestamptz) + make_interval(hours => 168)))
         OR ((7)::smallint = 7 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 JOIN organization_role o ON o.organization_id = (u('A')) AND o.id = mr.role_id
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND (mr.expires_at IS NULL OR mr.expires_at > (now())) AND o.priority >= (200))))
        
               AND (COALESCE((NULL)::uuid, (NULL)::uuid) IS NULL OR (r.name_folded, r.id) > (('')::text, COALESCE((NULL)::uuid, (NULL)::uuid)))
             ORDER BY r.name_folded, r.id
             LIMIT (51))
            UNION ALL
            (SELECT 1, NULL::uuid, m.id, m.name_search, m.id
             FROM member m
             WHERE m.organization_id = (u('A')) AND m.erased_at IS NULL AND (true)::boolean
               AND (NULL)::uuid IS NULL
               AND ((NULL)::uuid IS NULL OR m.id = (NULL))
               AND NOT EXISTS (SELECT 1 FROM staff_record x WHERE x.organization_id = (u('A')) AND x.member_id = m.id)
               AND (NOT (false)::boolean OR m.status = 2)
               AND NOT (false)::boolean AND NOT (false)::boolean AND (0)::int = 0
               AND (('')::text = '' OR m.name_search LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR ((true)::boolean AND lower(nx_unaccent(m.email_normalized)) LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        ))
               AND 
        ((7)::smallint = 0
         OR ((7)::smallint = 1 AND m.id IS NULL)
         OR ((7)::smallint = 3 AND m.status = 3)
         OR ((7)::smallint = 2 AND m.status <> 3
             AND (m.must_change_password
                  OR GREATEST(m.last_seen_at, (SELECT max(s.last_seen_at) FROM device_session s
                                               WHERE s.organization_id = (u('A')) AND s.member_id = m.id)) IS NULL))
         OR ((7)::smallint IN (4, 5) AND m.status <> 3
             AND NOT EXISTS (SELECT 1 FROM device_session s
                             WHERE s.organization_id = (u('A')) AND s.member_id = m.id AND s.revoked_at IS NULL
                               AND s.idle_expires_at > (now()) AND s.absolute_expires_at > (now()))
             AND date_trunc('milliseconds', GREATEST(m.last_seen_at, (SELECT max(s.last_seen_at) FROM device_session s
                                                                      WHERE s.organization_id = (u('A')) AND s.member_id = m.id)))
                 < date_trunc('milliseconds', (now())::timestamptz)
                   - make_interval(hours => CASE WHEN (7)::smallint = 4 THEN 720 ELSE 2160 END))
         OR ((7)::smallint = 6 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND date_trunc('milliseconds', mr.expires_at) > date_trunc('milliseconds', (now())::timestamptz)
                   AND date_trunc('milliseconds', mr.expires_at) <= date_trunc('milliseconds', (now())::timestamptz) + make_interval(hours => 168)))
         OR ((7)::smallint = 7 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 JOIN organization_role o ON o.organization_id = (u('A')) AND o.id = mr.role_id
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND (mr.expires_at IS NULL OR mr.expires_at > (now())) AND o.priority >= (200))))
        
               AND (COALESCE((NULL)::uuid, (NULL)::uuid) IS NULL
                    OR CASE WHEN (NULL)::uuid IS NOT NULL THEN (m.name_search, m.id) >= (('')::text, (NULL)::uuid)
                            ELSE (m.name_search, m.id) > (('')::text, (NULL)::uuid) END)
             ORDER BY m.name_search, m.id
             LIMIT (51))
            ORDER BY sort_name, sort_id, leg
            LIMIT (51)
        )
        SELECT p.record_id, p.member_id, COALESCE(r.name, m.display_name), p.sort_name,
               CASE WHEN r.id IS NULL THEN '' ELSE COALESCE(m.display_name, '') END,
               CASE WHEN (true)::boolean THEN COALESCE(m.email_normalized, '') ELSE '' END,
               COALESCE(r.email, ''), COALESCE(r.employee_code, ''), COALESCE(r.position, ''), COALESCE(r.department, ''),
               r.leaving_date,
               
        (SELECT c.expiry 
        FROM staff_contract c
        WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL
        ORDER BY c.signing_date DESC, c.expiry DESC NULLS FIRST, c.id DESC
        LIMIT 1
        )
         AS contract_expiry,
               CASE WHEN r.id IS NULL THEN NULL ELSE 
        (CASE WHEN r.gender = 0 THEN 1 ELSE 0 END
         | CASE WHEN r.birth_date IS NULL THEN 2 ELSE 0 END
         | CASE WHEN r.nationality = '' THEN 4 ELSE 0 END
         | CASE WHEN r.residence = '' THEN 8 ELSE 0 END
         | CASE WHEN r.id_number IS NULL THEN 16 ELSE 0 END
         | CASE WHEN r.qualification = '' THEN 32 ELSE 0 END
         | CASE WHEN r.position = '' THEN 64 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_contract c
                                 WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL) THEN 128 ELSE 0 END
         | CASE WHEN r.start_date IS NULL THEN 256 ELSE 0 END
         | CASE WHEN r.social_insurance = 0 THEN 512 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_pay p
                                 WHERE p.organization_id = (u('A')) AND p.record_id = r.id
                                   AND p.salary IS NOT NULL AND p.effective_date <= d.today) THEN 1024 ELSE 0 END)
         END AS missing,
               m.avatar_object_id
        FROM page p
        CROSS JOIN (SELECT (current_date)::date AS today) d
        LEFT JOIN staff_record r ON r.organization_id = (u('A')) AND r.id = p.record_id
        LEFT JOIN member m ON m.organization_id = (u('A')) AND m.id = p.member_id
        ORDER BY p.sort_name, p.sort_id, p.leg;

\echo people/noindex/sub-seen
EXPLAIN (ANALYZE, TIMING OFF, SUMMARY ON, COSTS OFF, BUFFERS OFF) WITH matching AS MATERIALIZED ((SELECT 0 AS leg, r.id AS record_id, m.id AS member_id, r.name_folded AS sort_name, r.id AS sort_id,
 CASE WHEN (4)::int=2 THEN NULLIF(lower(nx_unaccent(r.department)),'') END AS dep, CASE WHEN (4)::int=3 THEN r.start_date END AS started, CASE WHEN (4)::int=4 THEN GREATEST(m.last_seen_at,(SELECT max(z.last_seen_at) FROM device_session z WHERE z.organization_id=(u('A')) AND z.member_id=m.id)) END AS seen
             FROM staff_record r
             CROSS JOIN (SELECT (current_date)::date AS today) d
             LEFT JOIN member m ON m.organization_id = (u('A')) AND m.id = r.member_id AND m.erased_at IS NULL
             WHERE r.organization_id = (u('A'))
               AND ((NULL)::uuid IS NULL OR r.id = (NULL))
               AND ((NULL)::uuid IS NULL OR r.member_id = (NULL))
               AND (('')::text = '' OR r.search_folded LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR lower(nx_unaccent(r.email)) LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR m.name_search LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR ((true)::boolean AND lower(nx_unaccent(m.email_normalized)) LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        ))
               AND (NOT (false)::boolean OR NOT (
        (r.leaving_date <= d.today) IS TRUE
        ))
               AND (NOT (false)::boolean OR 
        (r.leaving_date <= d.today) IS TRUE
        )
               AND (NOT (false)::boolean OR 
        (CASE WHEN r.gender = 0 THEN 1 ELSE 0 END
         | CASE WHEN r.birth_date IS NULL THEN 2 ELSE 0 END
         | CASE WHEN r.nationality = '' THEN 4 ELSE 0 END
         | CASE WHEN r.residence = '' THEN 8 ELSE 0 END
         | CASE WHEN r.id_number IS NULL THEN 16 ELSE 0 END
         | CASE WHEN r.qualification = '' THEN 32 ELSE 0 END
         | CASE WHEN r.position = '' THEN 64 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_contract c
                                 WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL) THEN 128 ELSE 0 END
         | CASE WHEN r.start_date IS NULL THEN 256 ELSE 0 END
         | CASE WHEN r.social_insurance = 0 THEN 512 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_pay p
                                 WHERE p.organization_id = (u('A')) AND p.record_id = r.id
                                   AND p.salary IS NOT NULL AND p.effective_date <= d.today) THEN 1024 ELSE 0 END)
         <> 0)
               AND ((0)::int = 0 OR (
        (SELECT c.expiry 
        FROM staff_contract c
        WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL
        ORDER BY c.signing_date DESC, c.expiry DESC NULLS FIRST, c.id DESC
        LIMIT 1
        )
         <= (current_date)::date + (0)::int
                                     AND NOT (
        (r.leaving_date <= d.today) IS TRUE
        )))
               AND (NOT (false)::boolean OR 
        
        (r.leaving_date + make_interval(months => (
             SELECT months FROM staff_retention WHERE organization_id = (u('A')))))::date
         < d.today
        )
               AND 
        ((0)::smallint = 0
         OR ((0)::smallint = 1 AND m.id IS NULL)
         OR ((0)::smallint = 3 AND m.status = 3)
         OR ((0)::smallint = 2 AND m.status <> 3
             AND (m.must_change_password
                  OR GREATEST(m.last_seen_at, (SELECT max(s.last_seen_at) FROM device_session s
                                               WHERE s.organization_id = (u('A')) AND s.member_id = m.id)) IS NULL))
         OR ((0)::smallint IN (4, 5) AND m.status <> 3
             AND NOT EXISTS (SELECT 1 FROM device_session s
                             WHERE s.organization_id = (u('A')) AND s.member_id = m.id AND s.revoked_at IS NULL
                               AND s.idle_expires_at > (now()) AND s.absolute_expires_at > (now()))
             AND date_trunc('milliseconds', GREATEST(m.last_seen_at, (SELECT max(s.last_seen_at) FROM device_session s
                                                                      WHERE s.organization_id = (u('A')) AND s.member_id = m.id)))
                 < date_trunc('milliseconds', (now())::timestamptz)
                   - make_interval(hours => CASE WHEN (0)::smallint = 4 THEN 720 ELSE 2160 END))
         OR ((0)::smallint = 6 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND date_trunc('milliseconds', mr.expires_at) > date_trunc('milliseconds', (now())::timestamptz)
                   AND date_trunc('milliseconds', mr.expires_at) <= date_trunc('milliseconds', (now())::timestamptz) + make_interval(hours => 168)))
         OR ((0)::smallint = 7 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 JOIN organization_role o ON o.organization_id = (u('A')) AND o.id = mr.role_id
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND (mr.expires_at IS NULL OR mr.expires_at > (now())) AND o.priority >= (200))))
        
               AND ((NULL)::text IS NULL OR lower(nx_unaccent(r.department)) = lower(nx_unaccent((NULL)))) AND ((NULL)::uuid IS NULL OR EXISTS (SELECT 1 FROM member_role q WHERE q.organization_id=(u('A')) AND q.member_id=m.id AND q.role_id=(NULL) AND (q.expires_at IS NULL OR q.expires_at>(now()))))
) UNION ALL (SELECT 1, NULL::uuid, m.id, m.name_search, m.id,
 CASE WHEN (4)::int=2 THEN NULL::text END AS dep, CASE WHEN (4)::int=3 THEN NULL::date END AS started, CASE WHEN (4)::int=4 THEN GREATEST(m.last_seen_at,(SELECT max(z.last_seen_at) FROM device_session z WHERE z.organization_id=(u('A')) AND z.member_id=m.id)) END AS seen
             FROM member m
             WHERE m.organization_id = (u('A')) AND m.erased_at IS NULL AND (true)::boolean
               AND (NULL)::uuid IS NULL
               AND ((NULL)::uuid IS NULL OR m.id = (NULL))
               AND NOT EXISTS (SELECT 1 FROM staff_record x WHERE x.organization_id = (u('A')) AND x.member_id = m.id)
               AND (NOT (false)::boolean OR m.status = 2)
               AND NOT (false)::boolean AND NOT (false)::boolean AND (0)::int = 0
               AND (('')::text = '' OR m.name_search LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR ((true)::boolean AND lower(nx_unaccent(m.email_normalized)) LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        ))
               AND 
        ((0)::smallint = 0
         OR ((0)::smallint = 1 AND m.id IS NULL)
         OR ((0)::smallint = 3 AND m.status = 3)
         OR ((0)::smallint = 2 AND m.status <> 3
             AND (m.must_change_password
                  OR GREATEST(m.last_seen_at, (SELECT max(s.last_seen_at) FROM device_session s
                                               WHERE s.organization_id = (u('A')) AND s.member_id = m.id)) IS NULL))
         OR ((0)::smallint IN (4, 5) AND m.status <> 3
             AND NOT EXISTS (SELECT 1 FROM device_session s
                             WHERE s.organization_id = (u('A')) AND s.member_id = m.id AND s.revoked_at IS NULL
                               AND s.idle_expires_at > (now()) AND s.absolute_expires_at > (now()))
             AND date_trunc('milliseconds', GREATEST(m.last_seen_at, (SELECT max(s.last_seen_at) FROM device_session s
                                                                      WHERE s.organization_id = (u('A')) AND s.member_id = m.id)))
                 < date_trunc('milliseconds', (now())::timestamptz)
                   - make_interval(hours => CASE WHEN (0)::smallint = 4 THEN 720 ELSE 2160 END))
         OR ((0)::smallint = 6 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND date_trunc('milliseconds', mr.expires_at) > date_trunc('milliseconds', (now())::timestamptz)
                   AND date_trunc('milliseconds', mr.expires_at) <= date_trunc('milliseconds', (now())::timestamptz) + make_interval(hours => 168)))
         OR ((0)::smallint = 7 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 JOIN organization_role o ON o.organization_id = (u('A')) AND o.id = mr.role_id
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND (mr.expires_at IS NULL OR mr.expires_at > (now())) AND o.priority >= (200))))
        
               AND ((NULL)::text IS NULL OR '' = lower(nx_unaccent((NULL)))) AND ((NULL)::uuid IS NULL OR EXISTS (SELECT 1 FROM member_role q WHERE q.organization_id=(u('A')) AND q.member_id=m.id AND q.role_id=(NULL) AND (q.expires_at IS NULL OR q.expires_at>(now()))))
)),
page AS (SELECT * FROM matching ORDER BY dep NULLS LAST, started DESC NULLS LAST, seen DESC NULLS LAST, sort_name, sort_id, leg LIMIT (51) OFFSET (4950)::int)
SELECT (SELECT count(*) FROM matching), p.record_id, p.member_id, COALESCE(r.name, m.display_name), p.sort_name,
               CASE WHEN r.id IS NULL THEN '' ELSE COALESCE(m.display_name, '') END,
               CASE WHEN (true)::boolean THEN COALESCE(m.email_normalized, '') ELSE '' END,
               COALESCE(r.email, ''), COALESCE(r.employee_code, ''), COALESCE(r.position, ''), COALESCE(r.department, ''),
               r.leaving_date,
               
        (SELECT c.expiry 
        FROM staff_contract c
        WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL
        ORDER BY c.signing_date DESC, c.expiry DESC NULLS FIRST, c.id DESC
        LIMIT 1
        )
         AS contract_expiry,
               CASE WHEN r.id IS NULL THEN NULL ELSE 
        (CASE WHEN r.gender = 0 THEN 1 ELSE 0 END
         | CASE WHEN r.birth_date IS NULL THEN 2 ELSE 0 END
         | CASE WHEN r.nationality = '' THEN 4 ELSE 0 END
         | CASE WHEN r.residence = '' THEN 8 ELSE 0 END
         | CASE WHEN r.id_number IS NULL THEN 16 ELSE 0 END
         | CASE WHEN r.qualification = '' THEN 32 ELSE 0 END
         | CASE WHEN r.position = '' THEN 64 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_contract c
                                 WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL) THEN 128 ELSE 0 END
         | CASE WHEN r.start_date IS NULL THEN 256 ELSE 0 END
         | CASE WHEN r.social_insurance = 0 THEN 512 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_pay p
                                 WHERE p.organization_id = (u('A')) AND p.record_id = r.id
                                   AND p.salary IS NOT NULL AND p.effective_date <= d.today) THEN 1024 ELSE 0 END)
         END AS missing,
               m.avatar_object_id
        FROM page p
        CROSS JOIN (SELECT (current_date)::date AS today) d
        LEFT JOIN staff_record r ON r.organization_id = (u('A')) AND r.id = p.record_id
        LEFT JOIN member m ON m.organization_id = (u('A')) AND m.id = p.member_id
        ORDER BY p.sort_name, p.sort_id, p.leg;

\echo people/noindex/join-seen
EXPLAIN (ANALYZE, TIMING OFF, SUMMARY ON, COSTS OFF, BUFFERS OFF) WITH seen AS MATERIALIZED (SELECT member_id, max(last_seen_at) AS at FROM device_session WHERE organization_id=(u('A')) GROUP BY member_id), matching AS MATERIALIZED ((SELECT 0 AS leg, r.id AS record_id, m.id AS member_id, r.name_folded AS sort_name, r.id AS sort_id,
 CASE WHEN (4)::int=2 THEN NULLIF(lower(nx_unaccent(r.department)),'') END AS dep, CASE WHEN (4)::int=3 THEN r.start_date END AS started, CASE WHEN (4)::int=4 THEN GREATEST(m.last_seen_at,sx.at) END AS seen
             FROM staff_record r
             CROSS JOIN (SELECT (current_date)::date AS today) d
             LEFT JOIN member m ON m.organization_id = (u('A')) AND m.id = r.member_id AND m.erased_at IS NULL LEFT JOIN seen sx ON sx.member_id = m.id
             WHERE r.organization_id = (u('A'))
               AND ((NULL)::uuid IS NULL OR r.id = (NULL))
               AND ((NULL)::uuid IS NULL OR r.member_id = (NULL))
               AND (('')::text = '' OR r.search_folded LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR lower(nx_unaccent(r.email)) LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR m.name_search LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR ((true)::boolean AND lower(nx_unaccent(m.email_normalized)) LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        ))
               AND (NOT (false)::boolean OR NOT (
        (r.leaving_date <= d.today) IS TRUE
        ))
               AND (NOT (false)::boolean OR 
        (r.leaving_date <= d.today) IS TRUE
        )
               AND (NOT (false)::boolean OR 
        (CASE WHEN r.gender = 0 THEN 1 ELSE 0 END
         | CASE WHEN r.birth_date IS NULL THEN 2 ELSE 0 END
         | CASE WHEN r.nationality = '' THEN 4 ELSE 0 END
         | CASE WHEN r.residence = '' THEN 8 ELSE 0 END
         | CASE WHEN r.id_number IS NULL THEN 16 ELSE 0 END
         | CASE WHEN r.qualification = '' THEN 32 ELSE 0 END
         | CASE WHEN r.position = '' THEN 64 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_contract c
                                 WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL) THEN 128 ELSE 0 END
         | CASE WHEN r.start_date IS NULL THEN 256 ELSE 0 END
         | CASE WHEN r.social_insurance = 0 THEN 512 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_pay p
                                 WHERE p.organization_id = (u('A')) AND p.record_id = r.id
                                   AND p.salary IS NOT NULL AND p.effective_date <= d.today) THEN 1024 ELSE 0 END)
         <> 0)
               AND ((0)::int = 0 OR (
        (SELECT c.expiry 
        FROM staff_contract c
        WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL
        ORDER BY c.signing_date DESC, c.expiry DESC NULLS FIRST, c.id DESC
        LIMIT 1
        )
         <= (current_date)::date + (0)::int
                                     AND NOT (
        (r.leaving_date <= d.today) IS TRUE
        )))
               AND (NOT (false)::boolean OR 
        
        (r.leaving_date + make_interval(months => (
             SELECT months FROM staff_retention WHERE organization_id = (u('A')))))::date
         < d.today
        )
               AND 
        ((0)::smallint = 0
         OR ((0)::smallint = 1 AND m.id IS NULL)
         OR ((0)::smallint = 3 AND m.status = 3)
         OR ((0)::smallint = 2 AND m.status <> 3
             AND (m.must_change_password
                  OR GREATEST(m.last_seen_at, sx.at) IS NULL))
         OR ((0)::smallint IN (4, 5) AND m.status <> 3
             AND NOT EXISTS (SELECT 1 FROM device_session s
                             WHERE s.organization_id = (u('A')) AND s.member_id = m.id AND s.revoked_at IS NULL
                               AND s.idle_expires_at > (now()) AND s.absolute_expires_at > (now()))
             AND date_trunc('milliseconds', GREATEST(m.last_seen_at, sx.at))
                 < date_trunc('milliseconds', (now())::timestamptz)
                   - make_interval(hours => CASE WHEN (0)::smallint = 4 THEN 720 ELSE 2160 END))
         OR ((0)::smallint = 6 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND date_trunc('milliseconds', mr.expires_at) > date_trunc('milliseconds', (now())::timestamptz)
                   AND date_trunc('milliseconds', mr.expires_at) <= date_trunc('milliseconds', (now())::timestamptz) + make_interval(hours => 168)))
         OR ((0)::smallint = 7 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 JOIN organization_role o ON o.organization_id = (u('A')) AND o.id = mr.role_id
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND (mr.expires_at IS NULL OR mr.expires_at > (now())) AND o.priority >= (200))))
        
               AND ((NULL)::text IS NULL OR lower(nx_unaccent(r.department)) = lower(nx_unaccent((NULL)))) AND ((NULL)::uuid IS NULL OR EXISTS (SELECT 1 FROM member_role q WHERE q.organization_id=(u('A')) AND q.member_id=m.id AND q.role_id=(NULL) AND (q.expires_at IS NULL OR q.expires_at>(now()))))
) UNION ALL (SELECT 1, NULL::uuid, m.id, m.name_search, m.id,
 CASE WHEN (4)::int=2 THEN NULL::text END AS dep, CASE WHEN (4)::int=3 THEN NULL::date END AS started, CASE WHEN (4)::int=4 THEN GREATEST(m.last_seen_at,sx.at) END AS seen
             FROM member m LEFT JOIN seen sx ON sx.member_id = m.id
             WHERE m.organization_id = (u('A')) AND m.erased_at IS NULL AND (true)::boolean
               AND (NULL)::uuid IS NULL
               AND ((NULL)::uuid IS NULL OR m.id = (NULL))
               AND NOT EXISTS (SELECT 1 FROM staff_record x WHERE x.organization_id = (u('A')) AND x.member_id = m.id)
               AND (NOT (false)::boolean OR m.status = 2)
               AND NOT (false)::boolean AND NOT (false)::boolean AND (0)::int = 0
               AND (('')::text = '' OR m.name_search LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR ((true)::boolean AND lower(nx_unaccent(m.email_normalized)) LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        ))
               AND 
        ((0)::smallint = 0
         OR ((0)::smallint = 1 AND m.id IS NULL)
         OR ((0)::smallint = 3 AND m.status = 3)
         OR ((0)::smallint = 2 AND m.status <> 3
             AND (m.must_change_password
                  OR GREATEST(m.last_seen_at, sx.at) IS NULL))
         OR ((0)::smallint IN (4, 5) AND m.status <> 3
             AND NOT EXISTS (SELECT 1 FROM device_session s
                             WHERE s.organization_id = (u('A')) AND s.member_id = m.id AND s.revoked_at IS NULL
                               AND s.idle_expires_at > (now()) AND s.absolute_expires_at > (now()))
             AND date_trunc('milliseconds', GREATEST(m.last_seen_at, sx.at))
                 < date_trunc('milliseconds', (now())::timestamptz)
                   - make_interval(hours => CASE WHEN (0)::smallint = 4 THEN 720 ELSE 2160 END))
         OR ((0)::smallint = 6 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND date_trunc('milliseconds', mr.expires_at) > date_trunc('milliseconds', (now())::timestamptz)
                   AND date_trunc('milliseconds', mr.expires_at) <= date_trunc('milliseconds', (now())::timestamptz) + make_interval(hours => 168)))
         OR ((0)::smallint = 7 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 JOIN organization_role o ON o.organization_id = (u('A')) AND o.id = mr.role_id
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND (mr.expires_at IS NULL OR mr.expires_at > (now())) AND o.priority >= (200))))
        
               AND ((NULL)::text IS NULL OR '' = lower(nx_unaccent((NULL)))) AND ((NULL)::uuid IS NULL OR EXISTS (SELECT 1 FROM member_role q WHERE q.organization_id=(u('A')) AND q.member_id=m.id AND q.role_id=(NULL) AND (q.expires_at IS NULL OR q.expires_at>(now()))))
)),
page AS (SELECT * FROM matching ORDER BY dep NULLS LAST, started DESC NULLS LAST, seen DESC NULLS LAST, sort_name, sort_id, leg LIMIT (51) OFFSET (4950)::int)
SELECT (SELECT count(*) FROM matching), p.record_id, p.member_id, COALESCE(r.name, m.display_name), p.sort_name,
               CASE WHEN r.id IS NULL THEN '' ELSE COALESCE(m.display_name, '') END,
               CASE WHEN (true)::boolean THEN COALESCE(m.email_normalized, '') ELSE '' END,
               COALESCE(r.email, ''), COALESCE(r.employee_code, ''), COALESCE(r.position, ''), COALESCE(r.department, ''),
               r.leaving_date,
               
        (SELECT c.expiry 
        FROM staff_contract c
        WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL
        ORDER BY c.signing_date DESC, c.expiry DESC NULLS FIRST, c.id DESC
        LIMIT 1
        )
         AS contract_expiry,
               CASE WHEN r.id IS NULL THEN NULL ELSE 
        (CASE WHEN r.gender = 0 THEN 1 ELSE 0 END
         | CASE WHEN r.birth_date IS NULL THEN 2 ELSE 0 END
         | CASE WHEN r.nationality = '' THEN 4 ELSE 0 END
         | CASE WHEN r.residence = '' THEN 8 ELSE 0 END
         | CASE WHEN r.id_number IS NULL THEN 16 ELSE 0 END
         | CASE WHEN r.qualification = '' THEN 32 ELSE 0 END
         | CASE WHEN r.position = '' THEN 64 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_contract c
                                 WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL) THEN 128 ELSE 0 END
         | CASE WHEN r.start_date IS NULL THEN 256 ELSE 0 END
         | CASE WHEN r.social_insurance = 0 THEN 512 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_pay p
                                 WHERE p.organization_id = (u('A')) AND p.record_id = r.id
                                   AND p.salary IS NOT NULL AND p.effective_date <= d.today) THEN 1024 ELSE 0 END)
         END AS missing,
               m.avatar_object_id
        FROM page p
        CROSS JOIN (SELECT (current_date)::date AS today) d
        LEFT JOIN staff_record r ON r.organization_id = (u('A')) AND r.id = p.record_id
        LEFT JOIN member m ON m.organization_id = (u('A')) AND m.id = p.member_id
        ORDER BY p.sort_name, p.sort_id, p.leg;

\echo people/noindex/join-unseen30-seen
EXPLAIN (ANALYZE, TIMING OFF, SUMMARY ON, COSTS OFF, BUFFERS OFF) WITH seen AS MATERIALIZED (SELECT member_id, max(last_seen_at) AS at FROM device_session WHERE organization_id=(u('A')) GROUP BY member_id), matching AS MATERIALIZED ((SELECT 0 AS leg, r.id AS record_id, m.id AS member_id, r.name_folded AS sort_name, r.id AS sort_id,
 CASE WHEN (4)::int=2 THEN NULLIF(lower(nx_unaccent(r.department)),'') END AS dep, CASE WHEN (4)::int=3 THEN r.start_date END AS started, CASE WHEN (4)::int=4 THEN GREATEST(m.last_seen_at,sx.at) END AS seen
             FROM staff_record r
             CROSS JOIN (SELECT (current_date)::date AS today) d
             LEFT JOIN member m ON m.organization_id = (u('A')) AND m.id = r.member_id AND m.erased_at IS NULL LEFT JOIN seen sx ON sx.member_id = m.id
             WHERE r.organization_id = (u('A'))
               AND ((NULL)::uuid IS NULL OR r.id = (NULL))
               AND ((NULL)::uuid IS NULL OR r.member_id = (NULL))
               AND (('')::text = '' OR r.search_folded LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR lower(nx_unaccent(r.email)) LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR m.name_search LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR ((true)::boolean AND lower(nx_unaccent(m.email_normalized)) LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        ))
               AND (NOT (false)::boolean OR NOT (
        (r.leaving_date <= d.today) IS TRUE
        ))
               AND (NOT (false)::boolean OR 
        (r.leaving_date <= d.today) IS TRUE
        )
               AND (NOT (false)::boolean OR 
        (CASE WHEN r.gender = 0 THEN 1 ELSE 0 END
         | CASE WHEN r.birth_date IS NULL THEN 2 ELSE 0 END
         | CASE WHEN r.nationality = '' THEN 4 ELSE 0 END
         | CASE WHEN r.residence = '' THEN 8 ELSE 0 END
         | CASE WHEN r.id_number IS NULL THEN 16 ELSE 0 END
         | CASE WHEN r.qualification = '' THEN 32 ELSE 0 END
         | CASE WHEN r.position = '' THEN 64 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_contract c
                                 WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL) THEN 128 ELSE 0 END
         | CASE WHEN r.start_date IS NULL THEN 256 ELSE 0 END
         | CASE WHEN r.social_insurance = 0 THEN 512 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_pay p
                                 WHERE p.organization_id = (u('A')) AND p.record_id = r.id
                                   AND p.salary IS NOT NULL AND p.effective_date <= d.today) THEN 1024 ELSE 0 END)
         <> 0)
               AND ((0)::int = 0 OR (
        (SELECT c.expiry 
        FROM staff_contract c
        WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL
        ORDER BY c.signing_date DESC, c.expiry DESC NULLS FIRST, c.id DESC
        LIMIT 1
        )
         <= (current_date)::date + (0)::int
                                     AND NOT (
        (r.leaving_date <= d.today) IS TRUE
        )))
               AND (NOT (false)::boolean OR 
        
        (r.leaving_date + make_interval(months => (
             SELECT months FROM staff_retention WHERE organization_id = (u('A')))))::date
         < d.today
        )
               AND 
        ((4)::smallint = 0
         OR ((4)::smallint = 1 AND m.id IS NULL)
         OR ((4)::smallint = 3 AND m.status = 3)
         OR ((4)::smallint = 2 AND m.status <> 3
             AND (m.must_change_password
                  OR GREATEST(m.last_seen_at, sx.at) IS NULL))
         OR ((4)::smallint IN (4, 5) AND m.status <> 3
             AND NOT EXISTS (SELECT 1 FROM device_session s
                             WHERE s.organization_id = (u('A')) AND s.member_id = m.id AND s.revoked_at IS NULL
                               AND s.idle_expires_at > (now()) AND s.absolute_expires_at > (now()))
             AND date_trunc('milliseconds', GREATEST(m.last_seen_at, sx.at))
                 < date_trunc('milliseconds', (now())::timestamptz)
                   - make_interval(hours => CASE WHEN (4)::smallint = 4 THEN 720 ELSE 2160 END))
         OR ((4)::smallint = 6 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND date_trunc('milliseconds', mr.expires_at) > date_trunc('milliseconds', (now())::timestamptz)
                   AND date_trunc('milliseconds', mr.expires_at) <= date_trunc('milliseconds', (now())::timestamptz) + make_interval(hours => 168)))
         OR ((4)::smallint = 7 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 JOIN organization_role o ON o.organization_id = (u('A')) AND o.id = mr.role_id
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND (mr.expires_at IS NULL OR mr.expires_at > (now())) AND o.priority >= (200))))
        
               AND ((NULL)::text IS NULL OR lower(nx_unaccent(r.department)) = lower(nx_unaccent((NULL)))) AND ((NULL)::uuid IS NULL OR EXISTS (SELECT 1 FROM member_role q WHERE q.organization_id=(u('A')) AND q.member_id=m.id AND q.role_id=(NULL) AND (q.expires_at IS NULL OR q.expires_at>(now()))))
) UNION ALL (SELECT 1, NULL::uuid, m.id, m.name_search, m.id,
 CASE WHEN (4)::int=2 THEN NULL::text END AS dep, CASE WHEN (4)::int=3 THEN NULL::date END AS started, CASE WHEN (4)::int=4 THEN GREATEST(m.last_seen_at,sx.at) END AS seen
             FROM member m LEFT JOIN seen sx ON sx.member_id = m.id
             WHERE m.organization_id = (u('A')) AND m.erased_at IS NULL AND (true)::boolean
               AND (NULL)::uuid IS NULL
               AND ((NULL)::uuid IS NULL OR m.id = (NULL))
               AND NOT EXISTS (SELECT 1 FROM staff_record x WHERE x.organization_id = (u('A')) AND x.member_id = m.id)
               AND (NOT (false)::boolean OR m.status = 2)
               AND NOT (false)::boolean AND NOT (false)::boolean AND (0)::int = 0
               AND (('')::text = '' OR m.name_search LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR ((true)::boolean AND lower(nx_unaccent(m.email_normalized)) LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        ))
               AND 
        ((4)::smallint = 0
         OR ((4)::smallint = 1 AND m.id IS NULL)
         OR ((4)::smallint = 3 AND m.status = 3)
         OR ((4)::smallint = 2 AND m.status <> 3
             AND (m.must_change_password
                  OR GREATEST(m.last_seen_at, sx.at) IS NULL))
         OR ((4)::smallint IN (4, 5) AND m.status <> 3
             AND NOT EXISTS (SELECT 1 FROM device_session s
                             WHERE s.organization_id = (u('A')) AND s.member_id = m.id AND s.revoked_at IS NULL
                               AND s.idle_expires_at > (now()) AND s.absolute_expires_at > (now()))
             AND date_trunc('milliseconds', GREATEST(m.last_seen_at, sx.at))
                 < date_trunc('milliseconds', (now())::timestamptz)
                   - make_interval(hours => CASE WHEN (4)::smallint = 4 THEN 720 ELSE 2160 END))
         OR ((4)::smallint = 6 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND date_trunc('milliseconds', mr.expires_at) > date_trunc('milliseconds', (now())::timestamptz)
                   AND date_trunc('milliseconds', mr.expires_at) <= date_trunc('milliseconds', (now())::timestamptz) + make_interval(hours => 168)))
         OR ((4)::smallint = 7 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 JOIN organization_role o ON o.organization_id = (u('A')) AND o.id = mr.role_id
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND (mr.expires_at IS NULL OR mr.expires_at > (now())) AND o.priority >= (200))))
        
               AND ((NULL)::text IS NULL OR '' = lower(nx_unaccent((NULL)))) AND ((NULL)::uuid IS NULL OR EXISTS (SELECT 1 FROM member_role q WHERE q.organization_id=(u('A')) AND q.member_id=m.id AND q.role_id=(NULL) AND (q.expires_at IS NULL OR q.expires_at>(now()))))
)),
page AS (SELECT * FROM matching ORDER BY dep NULLS LAST, started DESC NULLS LAST, seen DESC NULLS LAST, sort_name, sort_id, leg LIMIT (51) OFFSET (0)::int)
SELECT (SELECT count(*) FROM matching), p.record_id, p.member_id, COALESCE(r.name, m.display_name), p.sort_name,
               CASE WHEN r.id IS NULL THEN '' ELSE COALESCE(m.display_name, '') END,
               CASE WHEN (true)::boolean THEN COALESCE(m.email_normalized, '') ELSE '' END,
               COALESCE(r.email, ''), COALESCE(r.employee_code, ''), COALESCE(r.position, ''), COALESCE(r.department, ''),
               r.leaving_date,
               
        (SELECT c.expiry 
        FROM staff_contract c
        WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL
        ORDER BY c.signing_date DESC, c.expiry DESC NULLS FIRST, c.id DESC
        LIMIT 1
        )
         AS contract_expiry,
               CASE WHEN r.id IS NULL THEN NULL ELSE 
        (CASE WHEN r.gender = 0 THEN 1 ELSE 0 END
         | CASE WHEN r.birth_date IS NULL THEN 2 ELSE 0 END
         | CASE WHEN r.nationality = '' THEN 4 ELSE 0 END
         | CASE WHEN r.residence = '' THEN 8 ELSE 0 END
         | CASE WHEN r.id_number IS NULL THEN 16 ELSE 0 END
         | CASE WHEN r.qualification = '' THEN 32 ELSE 0 END
         | CASE WHEN r.position = '' THEN 64 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_contract c
                                 WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL) THEN 128 ELSE 0 END
         | CASE WHEN r.start_date IS NULL THEN 256 ELSE 0 END
         | CASE WHEN r.social_insurance = 0 THEN 512 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_pay p
                                 WHERE p.organization_id = (u('A')) AND p.record_id = r.id
                                   AND p.salary IS NOT NULL AND p.effective_date <= d.today) THEN 1024 ELSE 0 END)
         END AS missing,
               m.avatar_object_id
        FROM page p
        CROSS JOIN (SELECT (current_date)::date AS today) d
        LEFT JOIN staff_record r ON r.organization_id = (u('A')) AND r.id = p.record_id
        LEFT JOIN member m ON m.organization_id = (u('A')) AND m.id = p.member_id
        ORDER BY p.sort_name, p.sort_id, p.leg;

\echo people/noindex/join-name
EXPLAIN (ANALYZE, TIMING OFF, SUMMARY ON, COSTS OFF, BUFFERS OFF) WITH seen AS MATERIALIZED (SELECT member_id, max(last_seen_at) AS at FROM device_session WHERE organization_id=(u('A')) GROUP BY member_id), matching AS MATERIALIZED ((SELECT 0 AS leg, r.id AS record_id, m.id AS member_id, r.name_folded AS sort_name, r.id AS sort_id,
 CASE WHEN (1)::int=2 THEN NULLIF(lower(nx_unaccent(r.department)),'') END AS dep, CASE WHEN (1)::int=3 THEN r.start_date END AS started, CASE WHEN (1)::int=4 THEN GREATEST(m.last_seen_at,sx.at) END AS seen
             FROM staff_record r
             CROSS JOIN (SELECT (current_date)::date AS today) d
             LEFT JOIN member m ON m.organization_id = (u('A')) AND m.id = r.member_id AND m.erased_at IS NULL LEFT JOIN seen sx ON sx.member_id = m.id
             WHERE r.organization_id = (u('A'))
               AND ((NULL)::uuid IS NULL OR r.id = (NULL))
               AND ((NULL)::uuid IS NULL OR r.member_id = (NULL))
               AND (('')::text = '' OR r.search_folded LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR lower(nx_unaccent(r.email)) LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR m.name_search LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR ((true)::boolean AND lower(nx_unaccent(m.email_normalized)) LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        ))
               AND (NOT (false)::boolean OR NOT (
        (r.leaving_date <= d.today) IS TRUE
        ))
               AND (NOT (false)::boolean OR 
        (r.leaving_date <= d.today) IS TRUE
        )
               AND (NOT (false)::boolean OR 
        (CASE WHEN r.gender = 0 THEN 1 ELSE 0 END
         | CASE WHEN r.birth_date IS NULL THEN 2 ELSE 0 END
         | CASE WHEN r.nationality = '' THEN 4 ELSE 0 END
         | CASE WHEN r.residence = '' THEN 8 ELSE 0 END
         | CASE WHEN r.id_number IS NULL THEN 16 ELSE 0 END
         | CASE WHEN r.qualification = '' THEN 32 ELSE 0 END
         | CASE WHEN r.position = '' THEN 64 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_contract c
                                 WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL) THEN 128 ELSE 0 END
         | CASE WHEN r.start_date IS NULL THEN 256 ELSE 0 END
         | CASE WHEN r.social_insurance = 0 THEN 512 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_pay p
                                 WHERE p.organization_id = (u('A')) AND p.record_id = r.id
                                   AND p.salary IS NOT NULL AND p.effective_date <= d.today) THEN 1024 ELSE 0 END)
         <> 0)
               AND ((0)::int = 0 OR (
        (SELECT c.expiry 
        FROM staff_contract c
        WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL
        ORDER BY c.signing_date DESC, c.expiry DESC NULLS FIRST, c.id DESC
        LIMIT 1
        )
         <= (current_date)::date + (0)::int
                                     AND NOT (
        (r.leaving_date <= d.today) IS TRUE
        )))
               AND (NOT (false)::boolean OR 
        
        (r.leaving_date + make_interval(months => (
             SELECT months FROM staff_retention WHERE organization_id = (u('A')))))::date
         < d.today
        )
               AND 
        ((0)::smallint = 0
         OR ((0)::smallint = 1 AND m.id IS NULL)
         OR ((0)::smallint = 3 AND m.status = 3)
         OR ((0)::smallint = 2 AND m.status <> 3
             AND (m.must_change_password
                  OR GREATEST(m.last_seen_at, sx.at) IS NULL))
         OR ((0)::smallint IN (4, 5) AND m.status <> 3
             AND NOT EXISTS (SELECT 1 FROM device_session s
                             WHERE s.organization_id = (u('A')) AND s.member_id = m.id AND s.revoked_at IS NULL
                               AND s.idle_expires_at > (now()) AND s.absolute_expires_at > (now()))
             AND date_trunc('milliseconds', GREATEST(m.last_seen_at, sx.at))
                 < date_trunc('milliseconds', (now())::timestamptz)
                   - make_interval(hours => CASE WHEN (0)::smallint = 4 THEN 720 ELSE 2160 END))
         OR ((0)::smallint = 6 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND date_trunc('milliseconds', mr.expires_at) > date_trunc('milliseconds', (now())::timestamptz)
                   AND date_trunc('milliseconds', mr.expires_at) <= date_trunc('milliseconds', (now())::timestamptz) + make_interval(hours => 168)))
         OR ((0)::smallint = 7 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 JOIN organization_role o ON o.organization_id = (u('A')) AND o.id = mr.role_id
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND (mr.expires_at IS NULL OR mr.expires_at > (now())) AND o.priority >= (200))))
        
               AND ((NULL)::text IS NULL OR lower(nx_unaccent(r.department)) = lower(nx_unaccent((NULL)))) AND ((NULL)::uuid IS NULL OR EXISTS (SELECT 1 FROM member_role q WHERE q.organization_id=(u('A')) AND q.member_id=m.id AND q.role_id=(NULL) AND (q.expires_at IS NULL OR q.expires_at>(now()))))
) UNION ALL (SELECT 1, NULL::uuid, m.id, m.name_search, m.id,
 CASE WHEN (1)::int=2 THEN NULL::text END AS dep, CASE WHEN (1)::int=3 THEN NULL::date END AS started, CASE WHEN (1)::int=4 THEN GREATEST(m.last_seen_at,sx.at) END AS seen
             FROM member m LEFT JOIN seen sx ON sx.member_id = m.id
             WHERE m.organization_id = (u('A')) AND m.erased_at IS NULL AND (true)::boolean
               AND (NULL)::uuid IS NULL
               AND ((NULL)::uuid IS NULL OR m.id = (NULL))
               AND NOT EXISTS (SELECT 1 FROM staff_record x WHERE x.organization_id = (u('A')) AND x.member_id = m.id)
               AND (NOT (false)::boolean OR m.status = 2)
               AND NOT (false)::boolean AND NOT (false)::boolean AND (0)::int = 0
               AND (('')::text = '' OR m.name_search LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        
                    OR ((true)::boolean AND lower(nx_unaccent(m.email_normalized)) LIKE 
        '%' || replace(replace(replace(lower(nx_unaccent(('')::text)), '\', '\\'), '%', '\%'), '_', '\_') || '%' ESCAPE '\'
        ))
               AND 
        ((0)::smallint = 0
         OR ((0)::smallint = 1 AND m.id IS NULL)
         OR ((0)::smallint = 3 AND m.status = 3)
         OR ((0)::smallint = 2 AND m.status <> 3
             AND (m.must_change_password
                  OR GREATEST(m.last_seen_at, sx.at) IS NULL))
         OR ((0)::smallint IN (4, 5) AND m.status <> 3
             AND NOT EXISTS (SELECT 1 FROM device_session s
                             WHERE s.organization_id = (u('A')) AND s.member_id = m.id AND s.revoked_at IS NULL
                               AND s.idle_expires_at > (now()) AND s.absolute_expires_at > (now()))
             AND date_trunc('milliseconds', GREATEST(m.last_seen_at, sx.at))
                 < date_trunc('milliseconds', (now())::timestamptz)
                   - make_interval(hours => CASE WHEN (0)::smallint = 4 THEN 720 ELSE 2160 END))
         OR ((0)::smallint = 6 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND date_trunc('milliseconds', mr.expires_at) > date_trunc('milliseconds', (now())::timestamptz)
                   AND date_trunc('milliseconds', mr.expires_at) <= date_trunc('milliseconds', (now())::timestamptz) + make_interval(hours => 168)))
         OR ((0)::smallint = 7 AND EXISTS (
                 SELECT 1 FROM member_role mr
                 JOIN organization_role o ON o.organization_id = (u('A')) AND o.id = mr.role_id
                 WHERE mr.organization_id = (u('A')) AND mr.member_id = m.id
                   AND (mr.expires_at IS NULL OR mr.expires_at > (now())) AND o.priority >= (200))))
        
               AND ((NULL)::text IS NULL OR '' = lower(nx_unaccent((NULL)))) AND ((NULL)::uuid IS NULL OR EXISTS (SELECT 1 FROM member_role q WHERE q.organization_id=(u('A')) AND q.member_id=m.id AND q.role_id=(NULL) AND (q.expires_at IS NULL OR q.expires_at>(now()))))
)),
page AS (SELECT * FROM matching ORDER BY dep NULLS LAST, started DESC NULLS LAST, seen DESC NULLS LAST, sort_name, sort_id, leg LIMIT (51) OFFSET (4950)::int)
SELECT (SELECT count(*) FROM matching), p.record_id, p.member_id, COALESCE(r.name, m.display_name), p.sort_name,
               CASE WHEN r.id IS NULL THEN '' ELSE COALESCE(m.display_name, '') END,
               CASE WHEN (true)::boolean THEN COALESCE(m.email_normalized, '') ELSE '' END,
               COALESCE(r.email, ''), COALESCE(r.employee_code, ''), COALESCE(r.position, ''), COALESCE(r.department, ''),
               r.leaving_date,
               
        (SELECT c.expiry 
        FROM staff_contract c
        WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL
        ORDER BY c.signing_date DESC, c.expiry DESC NULLS FIRST, c.id DESC
        LIMIT 1
        )
         AS contract_expiry,
               CASE WHEN r.id IS NULL THEN NULL ELSE 
        (CASE WHEN r.gender = 0 THEN 1 ELSE 0 END
         | CASE WHEN r.birth_date IS NULL THEN 2 ELSE 0 END
         | CASE WHEN r.nationality = '' THEN 4 ELSE 0 END
         | CASE WHEN r.residence = '' THEN 8 ELSE 0 END
         | CASE WHEN r.id_number IS NULL THEN 16 ELSE 0 END
         | CASE WHEN r.qualification = '' THEN 32 ELSE 0 END
         | CASE WHEN r.position = '' THEN 64 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_contract c
                                 WHERE c.organization_id = (u('A')) AND c.record_id = r.id AND c.contract_id IS NULL) THEN 128 ELSE 0 END
         | CASE WHEN r.start_date IS NULL THEN 256 ELSE 0 END
         | CASE WHEN r.social_insurance = 0 THEN 512 ELSE 0 END
         | CASE WHEN NOT EXISTS (SELECT 1 FROM staff_pay p
                                 WHERE p.organization_id = (u('A')) AND p.record_id = r.id
                                   AND p.salary IS NOT NULL AND p.effective_date <= d.today) THEN 1024 ELSE 0 END)
         END AS missing,
               m.avatar_object_id
        FROM page p
        CROSS JOIN (SELECT (current_date)::date AS today) d
        LEFT JOIN staff_record r ON r.organization_id = (u('A')) AND r.id = p.record_id
        LEFT JOIN member m ON m.organization_id = (u('A')) AND m.id = p.member_id
        ORDER BY p.sort_name, p.sort_id, p.leg;

