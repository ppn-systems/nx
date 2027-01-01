# Who may change which file of the portal after R1 and R2. Every file exactly one owner; every path of the plan exists.
# python3 owners.py [-v]   run over repo/
import os,re,sys,fnmatch,collections
R='repo/wasm/'; C='Nx.Web/Components/'; S='Nx.Web.ViewModels/Screens/'; P='Nx.Web/Pages/'; L='Nx.Web/Layout/'
OWN={
'R1':['Nx.Web/*.cs','Nx.Web/*.razor','Nx.Web.ViewModels/*.cs','Nx.Web/Services/*','Nx.Web.ViewModels/Abstractions/*','Nx.Web.ViewModels/Configuration/*','Nx.Web.ViewModels/Session/*','Nx.Web.ViewModels/Text/*',
  C+'{ActionMenu,ConfirmDialog,CustomerFilterBar,Fold,FoldGroup,ListState}.razor',C+'{CheckboxSelection,ReconnectingPage}.cs',
  C+'People/{MemberRoleNames,MemberSearchBox,MemberSearchStatus,MemberSelectBox,PersonFilter,PersonPortrait,PersonSignIn,PortraitWatch}.razor',
  L+'{ToastHost,ThemeChooser,LanguageSwitch,LegalLinks,Splash,ConfigError}.razor',
  S+'{AdminRights,ClientSubscription,ListLoad,LoadSequence,PageFolds,PeriodicRefresh,ScreenCommand,ScreenErrors}.cs',S+'People/{MemberSearch,MemberRow,MemberReading,PortraitLoader}.cs'],
'R2':[L+'{MainLayout,BrandMark}.razor',P+'Index.razor',S+'{NavArea,NavItem}.cs',S+'StaffRecords/StaffReminderWatch.cs'],
'R3':[P+'People/Members.razor',C+'People/{PeopleList,PersonAddDialog}.razor',C+'People/{Bulk,Dialogs}/*',C+'StaffRecords/StaffRetentionLine.razor',S+'People/{MembersScreen,PeopleListScreen,PersonAddForm,PersonInput,AccountCheck,AccountCheckRules,GiveSignInRequest}.cs',S+'People/{Bulk,Dialogs}/*',S+'StaffRecords/{StaffRetention,StaffListFilter,StaffMarks}.cs'],
'R4':[P+'People/{Member,StaffRecord}.razor',C+'People/{PersonPage,PersonMergeDialog,PersonPickDialog,MemberAccountView}.razor',C+'StaffRecords/*',S+'People/{MemberPageScreen,MemberPageState,MemberActivityScreen,PersonMerge}.cs',S+'StaffRecords/{StaffRecordScreen*,StaffRecordState,GiveSignInForm,StaffDates,StaffFigures,StaffLimits,StaffRevealedValue,StaffRoutes,StaffRowDeletion,StaffRowForm,StaffSecretForm,StaffSectionForm}.cs',S+'StaffRecords/RecordFiles/*'],
'R5':[P+'People/{Roles,RolePage,StaffReminders}.razor',P+'Organization/{Units,UnitMembers}.razor',C+'Access/*',S+'Access/*',S+'Organization/OrganizationUnit*.cs',S+'StaffRecords/StaffReminderListScreen.cs'],
'R6':[P+'Crm/*',C+'Crm/*',C+'OverviewFigure.razor',S+'Crm/*'],
'R7':[P+'Omnichannel/*',C+'Omnichannel/*',S+'Omnichannel/*'],
'R8':[P+'Organization/{Settings,Storage,Files,Rooms,Announcements,DataRequests}.razor',P+'People/Sessions.razor',C+'FileLibrary/*',C+'{StorageHolderTable,GroupSenderRequestDialogView}.razor',C+'People/RevokeSessionDialog.razor',S+'FileLibrary/*',S+'Organization/{Announcement*,DataRequests*,GroupSender*,OrganizationLogo*,OrganizationSettings*,Room*,SignInRules*,Storage*}.cs',S+'People/{DeviceSessionRevokeFailure,DeviceSessionsScreen}.cs'],
'R9':[P+'{Overview,Login}.razor',P+'Organization/Audit.razor',C+'{OverviewStatus,AuditSentence}.razor',L+'{AuthPage,ChangePasswordForm,LoginForm,PrivacyNoticeForm,ServerChoiceForm,ServerTrustForm}.razor',S+'{Overview*,LoginScreen,ChangePasswordScreen}.cs',S+'AuditLog/*'],
}
def expand(p):
    m=re.search(r'\{([^}]*)\}',p)
    return [x for a in m[1].split(',') for x in expand(p[:m.start()]+a+p[m.end():])] if m else [p]
def under(f,p):
    if '/' in p and p.count('/')==f.count('/') or p.endswith('/*'): return fnmatch.fnmatchcase(f,p) and (p.count('/')==f.count('/') or p.endswith('/*') and p.count('/')>=3 or p.count('/')==f.count('/'))
    return False
files=[os.path.relpath(os.path.join(d,x),R) for t in ('Nx.Web','Nx.Web.ViewModels') for d,_,fs in os.walk(R+t) if not re.search(r'/(obj|bin)(/|$)',d) for x in fs if x.endswith(('.razor','.cs'))]
bad=0; got=collections.defaultdict(list)
for g,ps in OWN.items():
    for p in [x for q in ps for x in expand(q)]:
        hit=[f for f in files if under(f,p)]
        if not hit: bad+=1; print('NO SUCH FILE',g,p)
        for f in hit: got[f].append((g,p))
for f in files:
    o=got.get(f,[]); exact=[x for x in o if '*' not in x[1]]
    gs={x[0] for x in (exact or o)}
    if len(gs)!=1: bad+=1; print('OWNERS',sorted(gs),f)
    elif '-v' in sys.argv: print(next(iter(gs)),f)
print(len(files),'files,',bad,'faults')
for q in ("class=\"toolbar","<FilterBar","<CustomerFilterBar","<ConfirmDialog","<FoldGroup"):
    print(q,[os.path.basename(f) for f in files if q in open(R+f,encoding='utf8').read()])
