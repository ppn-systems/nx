\set ON_ERROR_STOP 1
SET session_replication_role = replica;
CREATE FUNCTION u(k text) RETURNS uuid LANGUAGE sql IMMUTABLE AS $$ SELECT md5(k)::uuid $$;
CREATE FUNCTION nm(i int) RETURNS text LANGUAGE sql IMMUTABLE AS $$ SELECT (ARRAY['Nguyễn','Trần','Lê','Phạm','Hoàng','Phan','Vũ','Đặng','Bùi','Đỗ'])[1+i%10]||' '||(ARRAY['Thị','Văn','Ngọc','Đức','Thanh','Quốc','Khánh'])[1+i%7]||' '||(ARRAY['Lan','Hùng','Mai','Tuấn','Linh','Ánh','Khoa','Yến','Phúc','Trang','Việt'])[1+(i*7)%11] $$;
INSERT INTO organization(id,slug,name,status) VALUES (u('A'),'a','A',1),(u('B'),'b','B',1) ON CONFLICT DO NOTHING;
INSERT INTO member(organization_id,id,display_name,email_normalized,organization_role,status,last_seen_at)
 SELECT u(o),u(o||'m'||i),nm(i)||' '||i%97,'u'||i||'@example.test',2,CASE WHEN i%20=0 THEN 3 ELSE 2 END,now()-i*interval '17 min' FROM unnest(ARRAY['A','B']) o, generate_series(1,5600) i;
INSERT INTO organization_role(organization_id,id,slug,display_name,priority,authority_tier) SELECT u('A'),u('r'||i),'r'||i,'Vai '||i,100+i,1 FROM generate_series(1,20) i;
INSERT INTO member_role(organization_id,member_id,role_id) SELECT u('A'),u('Am'||i),u('r'||(1+i%20)) FROM generate_series(1,5600) i;
INSERT INTO device_session(organization_id,id,member_id,device_id,device_name,token_hash,last_seen_at,idle_expires_at,absolute_expires_at)
 SELECT u('A'),u('s'||i||'-'||k),u('Am'||i),u('d'||i||'-'||k),'x',decode(md5(i||'-'||k),'hex'),now()-i*interval '13 min',now()+interval '30 days',now()+interval '60 days' FROM generate_series(1,5600) i,generate_series(1,2) k;
INSERT INTO staff_record(organization_id,id,member_id,name,employee_code,position,department,start_date,leaving_date,created_at,updated_at)
 SELECT u('A'),u('p'||i),CASE WHEN i<=5200 THEN u('Am'||i) END,nm(i)||' '||i%97,'NV'||i,'Nhân viên',(ARRAY['Kinh doanh','Kho vận','Kế toán','Nhân sự','Kỹ thuật','Tiếp thị','Chăm sóc khách hàng',''])[1+i%8],current_date-(i%3000),CASE WHEN i%15=0 THEN current_date-i%900 END,now(),now() FROM generate_series(1,5800) i;
INSERT INTO staff_contract(organization_id,id,record_id,contract_type,signing_date,expiry) SELECT u('A'),u('c'||i||'-'||k),u('p'||i),1,current_date-400*k,current_date+(i%700) FROM generate_series(1,5800) i,generate_series(1,2) k;
INSERT INTO staff_pay(organization_id,id,record_id,effective_date,salary) SELECT u('A'),u('y'||i||'-'||k),u('p'||i),current_date-300*k,'\x01' FROM generate_series(1,5800) i,generate_series(1,2) k WHERE i%3<>0;
INSERT INTO omni_channel_account(organization_id,id,channel_kind,display_name,state,created_by_member_id) SELECT u('A'),u('ch'||i),1+i%2,'Kênh '||i,1,u('Am1') FROM generate_series(1,20) i;
INSERT INTO omni_routing_settings(organization_id,channel_account_id,visibility) SELECT u('A'),u('ch'||i),(SELECT CASE WHEN i%2=0 THEN 1 ELSE 0 END)::smallint FROM generate_series(1,20) i;
INSERT INTO omni_contact(organization_id,id,display_name,phone,created_at,last_message_at) SELECT u('A'),u('k'||i),nm(i)||' '||i%997,CASE WHEN i%3>0 THEN '09'||lpad(i::text,8,'0') END,now()-i*interval '9 min',CASE WHEN i%10<9 THEN now()-i*interval '3 min' END FROM generate_series(1,100000) i;
INSERT INTO omni_conversation(organization_id,id,channel_account_id,contact_id,provider_thread_id,state,last_message_at,assignee_member_ids) SELECT u('A'),u('v'||i),u('ch'||(1+i%20)),u('k'||i),'t'||i,1,now()-i*interval '3 min',CASE WHEN i%4=0 THEN '{}'::uuid[] ELSE ARRAY[u('Am'||(1+i%60))] END FROM generate_series(1,100000) i WHERE i%10<9;
INSERT INTO omni_deal(organization_id,id,contact_id,stage_id,channel_account_id,outcome,opened_at,changed_at,closed_at) SELECT u('A'),u('w'||i),u('k'||(1+(i*7)%100000)),u('st'||i%6),u('ch1'),1,now(),now(),now()-i*interval '11 min' FROM generate_series(1,30000) i;
INSERT INTO room(organization_id,id,kind,name,member_count,created_by,created_at) SELECT u('A'),u('o'||i),2+i%2,'Nhóm '||nm(i)||' '||i,20,u('Am1'),now()-i*interval '1 h' FROM generate_series(1,2000) i;
INSERT INTO room_member(organization_id,room_id,member_id,role) SELECT u('A'),u('o'||i),u('Am'||(1+(i*31+k)%5600)),CASE WHEN k=1 THEN 3 ELSE 1 END FROM generate_series(1,2000) i,generate_series(1,20) k;
INSERT INTO message(organization_id,id,room_id,seq,mod_seq,sender_id,kind,body,created_at) SELECT u('A'),u('g'||i||'-'||k),u('o'||i),k,k,u('Am1'),0,'x',now()-i*interval '1 h' FROM generate_series(1,2000) i,generate_series(1,25) k;
INSERT INTO audit_log(organization_id,id,actor_member_id,target_member_id,action,detail_json,created_at)
 SELECT u(CASE WHEN i%5=0 THEN 'B' ELSE 'A' END),(lpad(to_hex((extract(epoch from now()-(250000-i)*interval '30 s')*1000)::bigint),12,'0')||'7'||substr(md5(i::text),1,3)||'8'||substr(md5(i::text),4,15))::uuid,u('Am'||(1+i%5600)),u('Am'||(1+i%800)),(1+(i::bigint*7919)%97%90)::smallint,'{"a":1}',now()-(250000-i)*interval '30 s' FROM generate_series(1,250000) i;
SET session_replication_role = origin;
GRANT EXECUTE ON FUNCTION u(text) TO PUBLIC;
CREATE ROLE rt LOGIN NOSUPERUSER NOBYPASSRLS IN ROLE nx_app;
VACUUM ANALYZE;
SELECT count(*), pg_size_pretty(pg_database_size(current_database())) FROM audit_log;
SET session_replication_role = replica;
INSERT INTO room(organization_id,id,kind,name,member_count,created_by,created_at) VALUES (u('A'),u('big'),2,'Toàn công ty',5600,u('Am1'),now());
INSERT INTO room_member(organization_id,room_id,member_id,role) SELECT u('A'),u('big'),u('Am'||i),CASE WHEN i=1 THEN 3 ELSE 1 END FROM generate_series(1,5600) i;
UPDATE audit_log SET action=5 WHERE ctid IN (SELECT ctid FROM audit_log WHERE organization_id=u('A') LIMIT 30);
SET session_replication_role = origin; VACUUM ANALYZE;
