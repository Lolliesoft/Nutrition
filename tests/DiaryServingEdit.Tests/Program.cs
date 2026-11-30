using NutritionDiary.Wpf;
void Check(bool condition,string message){if(!condition)throw new Exception(message);}
var n=new Nutrients(260,36,7,13.5,null,null,null,null,null,null);
var food=new Food(123,"Macaroni & Beef","Branded","g",226.8,n);
var full=new Serving("container (8 oz)",226.8);var grams=new Serving("100 g",100);var singleGram=new Serving("g",1);
var row=new DiaryEntry(12,"2026-11-27","Afternoon snack",food.Name,full.Label,1,n){FoodId=123,FoodKind="Branded"};
var plan=DiaryServingEdit.Create(row,food,new[]{full,grams,singleGram});
Check(plan.Verified&&plan.Options.Count==3&&plan.Initial==full,"original serving and options");
Check(plan.Calculate(full,1)==n,"opening / applying unchanged preserves values");
var half=plan.Calculate(full,.5);Check(half.Calories==130&&half.Carbs==18&&half.Fat==3.5&&half.Protein==6.75&&half.Sodium is null,"half portion and unknowns");
Check(Math.Abs(plan.Calculate(grams,1).Calories!.Value-260*100/226.8)<1e-9,"unit conversion");
var edited=row with{Serving=grams.Label,Quantity=1,Nutrition=plan.Calculate(grams,1)};
var second=DiaryServingEdit.Create(edited,food,new[]{full,grams});Check(second.Verified&&Math.Abs(second.Calculate(full,1).Calories!.Value-260)<1e-9,"reopen and reverse serving conversion");
var changed=DiaryServingEdit.Create(row,food with{Nutrition=n with{Calories=300}},new[]{full,grams});Check(!changed.Verified&&changed.Options.Count==1&&changed.Calculate(changed.Initial,.5).Calories==130,"changed formulation preserves snapshot");
var unknown=DiaryServingEdit.Create(row,null,Array.Empty<Serving>());Check(!unknown.Verified&&unknown.Calculate(unknown.Initial,2).Calories==520,"missing food supports quantity changes");
var ambiguous=DiaryServingEdit.Create(row,food,new[]{full,full with{Amount=200},grams});Check(!ambiguous.Verified,"ambiguous serving labels do not convert");
foreach(var invalid in new[]{0d,-1d,double.NaN,double.PositiveInfinity,double.MaxValue}){bool rejected=false;try{plan.Calculate(full,invalid);}catch(ArgumentException){rejected=true;}Check(rejected,"reject invalid or overflowing quantity");}
Console.WriteLine("Diary serving edit tests passed.");
