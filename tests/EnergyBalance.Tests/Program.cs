using CalorieContext.Core;
static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
Check(EnergyBalance.Adjustment(null)==0,"Default fixed budget");
Check(EnergyBalance.Budget(2000,300,0)==2000,"Fixed");
Check(EnergyBalance.Budget(2000,300,50)==2150,"Partial");
Check(EnergyBalance.Budget(2000,300,100)==2300,"Full");
Check(EnergyBalance.Budget(null,300,100)==null,"Missing target");
Check(EnergyBalance.Net(1600,300)==1300,"Net logged");
Check(EnergyBalance.Net(null,300)==null,"Unknown food remains unknown");
Check(!EnergyBalance.IsActive("unspecified")&&!EnergyBalance.IsActive("other"),"Unknown energy basis no credit");
Check(EnergyBalance.IsActive("met")&&EnergyBalance.IsActive("device-active")&&EnergyBalance.IsActive("manual-active")&&EnergyBalance.IsActive("custom-active"),"Active sources");
var value=EnergyBalance.Estimate(3.8,70/0.45359237,30);
Check(value.HasValue&&Math.Abs(value.Value-102.9)<1e-8,"Active MET estimate");
Check(EnergyBalance.Estimate(3.8,0,30)==null&&EnergyBalance.Estimate(3.8,70,0)==null&&EnergyBalance.Estimate(double.NaN,70,30)==null,"Invalid inputs");
Check(ExerciseMetCatalog.Find("Walking: Outdoor, 3.0 mph, moderate pace")?.Code=="17190","Verified mapping");
Check(ExerciseMetCatalog.Find("Walking: Outdoor, 3.5 mph, uphill")==null,"No guessed incline");
Console.WriteLine("Energy balance tests passed.");
