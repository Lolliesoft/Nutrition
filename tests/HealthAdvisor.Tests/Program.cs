using CalorieSoft.Core;
static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS: "+name);}
var n=new HealthNutrition(200,5,600,10,null,2,8,12);
Check(HealthAdvisor.Evaluate(new(),n).Count==0,"opt-in only");
var p=new HealthProfile(true,true,true,StoneType.Unknown,2300,20,1000);
var result=HealthAdvisor.Evaluate(p,n);
Check(result.Any(x=>x.Level=="Review portion"&&x.Message.Contains("Sodium")),"portion budget warning");
Check(result.Any(x=>x.Message.Contains("Dietary calcium: unknown")),"unknown calcium");
Check(result.Any(x=>x.Message.Contains("Stone type unknown")),"unknown type");
Check(!HealthAdvisor.Evaluate(p,n,true).Any(x=>x.Level=="Review portion"),"day not portion");
Check(HealthAdvisor.Evaluate(p,n with {Sodium=2500},true).Any(x=>x.Level=="Over budget"),"over budget");
Check(HealthAdvisor.Evaluate(p,n with {Sodium=null}).Any(x=>x.Level=="Unknown"),"unknown sodium");
Check(HealthAdvisor.Evaluate(p with {Stone=StoneType.UricAcid},n).Any(x=>x.Message.Contains("Purines are not")),"uric acid missing data");
Check(!HealthAdvisor.Evaluate(p,n,foodName:"Almonds").Any(x=>x.Level=="Review ingredients"),"no oxalate warning when stone unknown");
Check(HealthAdvisor.Evaluate(p with {Stone=StoneType.CalciumOxalate},n,foodName:"Almonds").Any(x=>x.Level=="Review ingredients"),"conditional ingredient review");
