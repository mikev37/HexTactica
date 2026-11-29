import json,sys
C={0:'LevelStart',1:'UnitEnters',2:'UnitKilled',3:'BuildingCaptured',4:'BuildingDestroyed',5:'DayReached',6:'UnitsInArea',10:'UnitDamaged',11:'TurnOver',12:'UnitHealed',13:'UnitStarving',17:'After',18:'AllOf',19:'AnyOf',20:'NoneOf',21:'TurnStarted',22:'UnitsAtMost',23:'BuildingOwned',24:'UnitCutOff',25:'UnitsAtLeast',26:'UnitSelected',28:'UnitSpent',29:'UnitSpotted',30:'UnitBoarded',31:'UnitUnloaded',34:'MoveProposed',35:'EnemyInspected',36:'AttackProposed',37:'Ambush',38:'UnitMoved',39:'UnitsExposed'}
A={0:'Say',1:'Cam',2:'Mark',3:'Unmark',6:'Win',7:'Lose',8:'Spawn',9:'Give',16:'SetStat',17:'Enable',18:'Disable',20:'Destroy',22:'Reset',23:'Ready',24:'Wait',25:'Frame',26:'Order',28:'Fog',29:'Strike',30:'Place',31:'MarkReach',32:'Salute'}
d=json.load(open(sys.argv[1]))
for t in d['script']['Triggers']:
    f=[]
    for k in ['Side','UnitKind','UnitTag','Value','Count','Parts','AfterTrigger','TileX','TileY','Radius','InArea','Delay','Repeat','SeenBy','WaitForAnimations']:
        if k in t and t[k] not in ('',[],0,False,None) and not (k=='SeenBy' and t[k]==-2) and not (k=='Count' and t[k]==1) and not (k=='WaitForAnimations' and t[k]) and not (k=='Side' and t[k]==-1):
            f.append(f"{k}={t[k]}")
    print(("  " if t['Enabled'] else "- ")+t['Name'],"|",C.get(t['Condition'],t['Condition']),", ".join(f))
    for a in t['Actions']:
        x=A.get(a['Type'],a['Type'])
        if x=='Say': print("      Say:", " / ".join(l['Character']+": "+l['Text'][:70] for l in a['Lines']))
        elif x in('Enable','Disable','Reset'): print("     ",x,a.get('Trigger'))
        elif x=='Wait' and a.get('Seconds',1)==0: pass
        else: print("     ",x, {k:v for k,v in a.items() if k in('AtUnit','TileX','TileY','UnitTag','UnitSide','Side','UnitKind','TargetSide','Target','MarkerId','Text','Value','OutOfSight','Zoom','Seconds','Stat') and v not in ('',0,False,-1)})
