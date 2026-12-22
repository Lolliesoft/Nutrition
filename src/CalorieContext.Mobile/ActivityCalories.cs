using CalorieContext.Core;

namespace CalorieContext.Mobile;

internal sealed record ActivityPace(string Sport, string Pace, double Met, string Code, string Category, string Keywords)
{
    internal string Name => $"{Sport} · {Pace}";

    // The first two digits identify the source table, independently of our browsing categories.
    internal string Reference => "https://pacompendium.com/" + (Code[..2] switch
    {
        "01" => "bicycling/",
        "02" => "conditioning-exercise/",
        "03" => "dancing/",
        "04" => "fishing-hunting/",
        "05" => "home-activities/",
        "06" => "home-repair/",
        "08" => "lawn-garden/",
        "12" => "running/",
        "15" => "sports/",
        "17" => "walking/",
        "18" => "water-activities/",
        "19" => "winter-activities/",
        "22" => "video-games/",
        _ => throw new InvalidOperationException($"Unknown Compendium activity code {Code}.")
    });
}

internal static class ActivityCalories
{
    // 2024 Adult Compendium of Physical Activities, ages 19–59. Each choice records the
    // full source code, gross MET value and our short label for the matching conditions.
    // Estimate subtracts resting energy once. Never infer an intensity from a typed name.
    internal static readonly ActivityPace[] Paces = BuildPaces();

    private static ActivityPace[] BuildPaces()
    {
        const string Foot = "Walking & running";
        const string Cycle = "Cycling";
        const string Gym = "Gym & fitness";
        const string Dance = "Dance";
        const string Sport = "Sports";
        const string Water = "Water sports";
        const string Winter = "Winter sports";
        const string Home = "Home & garden";
        const string Outdoors = "Outdoors";

        var result = new List<ActivityPace>();
        void Add(string category, string sport, string keywords, params (string Code, double Met, string Pace)[] options)
        {
            foreach (var (code, met, pace) in options)
                result.Add(new(sport, pace, met, code, category, keywords));
        }

        // Keep names, codes and order for estimates already saved with v0.7.330.
        Add(Foot, "Walking", "walk stroll outdoor pavement level",
            ("17152", 2.8, "Slow · 2 mph"),
            ("17170", 3.0, "Easy · 2.5 mph"),
            ("17190", 3.8, "Moderate · 3 mph"),
            ("17200", 4.8, "Brisk · 3.5 mph"),
            ("17220", 5.5, "Very brisk · 4 mph"));
        Add(Foot, "Running", "run jog road pace",
            ("12028", 6.5, "4–4.2 mph"),
            ("12030", 8.5, "5–5.2 mph"),
            ("12045", 9.0, "5.5–5.8 mph"),
            ("12050", 9.3, "6–6.3 mph"),
            ("12070", 11.0, "7 mph"),
            ("12090", 12.0, "8 mph"));
        Add(Cycle, "Cycling", "biking bike ride bicycle road pedal stationary watts",
            ("01010", 4.0, "Leisure · Under 10 mph"),
            ("01020", 6.8, "Light · 10–11.9 mph"),
            ("01030", 8.0, "Moderate · 12–13.9 mph"),
            ("01040", 10.0, "Fast · 14–15.9 mph"),
            ("01214", 4.0, "Stationary · 50 W"));
        Add(Winter, "Ice hockey", "puck rink skating shinny",
            ("15360", 8.0, "General play"),
            ("15362", 10.0, "Competitive"));
        Add(Gym, "Yoga", "flow stretching flexibility mat",
            ("02150", 2.3, "Hatha"),
            ("02185", 2.7, "Vinyasa"),
            ("02160", 4.0, "Power"));
        Add(Gym, "Pilates", "core mat flexibility",
            ("02105", 2.8, "General"),
            ("02103", 1.8, "Traditional mat"));
        Add(Gym, "Strength", "lifting weights gym resistance weightlifting bodyweight bodybuilding",
            ("02056", 3.0, "Body weight · General"),
            ("02057", 6.5, "Body weight · High intensity"),
            ("02054", 3.5, "Weights · 8–15 reps per set"),
            ("02050", 6.0, "Weights · Vigorous"));

        Add(Foot, "Treadmill walking", "walking pad indoor belt flat level",
            ("17349", 3.0, "2–2.4 mph · 0% grade"),
            ("17352", 3.5, "2.5–2.9 mph · 0% grade"),
            ("17355", 3.8, "3–3.4 mph · 0% grade"),
            ("17358", 4.8, "3.5–3.9 mph · 0% grade"),
            ("17361", 5.8, "4–4.4 mph · 0% grade"),
            ("17364", 6.8, "4.5–4.9 mph · 0% grade"));
        // Running codes 124xx are curved belt only. The 5% inclines below use uphill codes.
        Add(Foot, "Treadmill running", "run jogging indoor incline uphill",
            ("12405", 5.3, "Curved · 3–3.9 mph"),
            ("12408", 6.5, "Curved · 4–4.9 mph"),
            ("12410", 11.0, "Curved · 5–5.9 mph"),
            ("12412", 12.0, "Curved · 7–7.9 mph"),
            ("12414", 14.0, "Curved · 8–8.9 mph"),
            ("12255", 10.3, "4.5 mph · 5% grade"),
            ("12260", 13.3, "6 mph · 5% grade"),
            ("12265", 15.5, "7 mph · 5% grade"));
        Add(Foot, "Jogging", "run jog walk intervals cardio",
            ("12020", 7.5, "Choose your pace"),
            ("12025", 4.8, "In place"),
            ("12010", 6.0, "Walk with under 10 min jogging"));
        Add(Foot, "Hiking", "hike trails trekking hills countryside",
            ("17081", 3.8, "Gentle hills · No pack"),
            ("17082", 5.3, "Normal pace · Hills, no pack"),
            ("17080", 6.0, "Cross-country"),
            ("17012", 7.8, "With a daypack"));
        Add(Foot, "Hill walking", "hilly incline uphill hiking climb ascent",
            ("17034", 5.3, "Brisk · 1–5% grade, no load"),
            ("17035", 7.0, "Brisk · 6–10% grade, no load"),
            ("17036", 8.8, "Slow · 11–20% grade, no load"));
        Add(Foot, "Backpacking", "rucking hiking trek loaded pack",
            ("17010", 7.0, "General"),
            ("17045", 6.5, "10–20 lb · 5–10% grade"),
            ("17050", 7.5, "21–40 lb · 3–10% grade"));
        Add(Foot, "Dog walking", "pet walk puppy leash", ("17165", 3.0, "Out for a walk"));
        Add(Foot, "Stroller walking", "baby pram pushchair walk kids", ("17100", 3.8, "With child · 2.5–3.1 mph"));
        Add(Foot, "Nordic walking", "poles trekking hiking",
            ("17302", 4.3, "Level · 2.5–3.5 mph"),
            ("17304", 5.3, "Level · 3.6–4.4 mph"),
            ("17310", 8.8, "Uphill · Moderate"));
        Add(Foot, "Stair climbing", "steps stairs flights climb",
            ("17133", 4.5, "Slow ascent"),
            ("17131", 6.8, "Regular ascent"),
            ("17134", 9.3, "Fast · Single steps"),
            ("17138", 7.5, "Up and down"),
            ("17070", 3.5, "Down only"));
        Add(Foot, "Track running", "run practice athletics stadium",
            ("12180", 10.0, "Team practice"),
            ("12184", 18.0, "Race · 500–1,500 m"),
            ("12186", 19.3, "Race · 2,000–3,000 m"));
        Add(Foot, "Cross-country running", "run trail terrain off road", ("12140", 9.3, "Cross-country course"));
        Add(Foot, "Stroller running", "baby jogging pram pushchair",
            ("12593", 10.0, "Outdoors · 5 mph"),
            ("12595", 11.5, "Outdoors · 6 mph"));

        Add(Cycle, "Mountain biking", "mtb bicycle trail ride cycling",
            ("01009", 8.5, "Regular trail ride"),
            ("01003", 14.0, "Hard uphill ride"),
            ("01004", 16.0, "Racing"));
        Add(Cycle, "BMX", "bike bicycle cycle stunts", ("01008", 8.5, "Riding"));
        Add(Cycle, "E-bike", "ebike electric bicycle cycling e bike",
            ("01088", 4.0, "High assistance"),
            ("01084", 6.0, "Low assistance"),
            ("01080", 6.8, "Motor off"));
        Add(Cycle, "Stationary cycling", "exercise bike indoor bicycle trainer pedal watts",
            ("01200", 6.8, "General"),
            ("01210", 3.5, "25–30 W"),
            ("01216", 5.0, "60 W"),
            ("01218", 5.8, "70–80 W"),
            ("01220", 6.0, "90–100 W"),
            ("01224", 6.8, "101–125 W"),
            ("01228", 8.0, "126–150 W"),
            ("01232", 10.3, "151–199 W"),
            ("01236", 10.8, "200–229 W"),
            ("01240", 12.5, "230–250 W"));
        Add(Cycle, "Spin class", "spinning bike rpm indoor cycling group stationary",
            ("01270", 9.0, "Instructor-led ride"));
        Add(Cycle, "Virtual cycling", "indoor bike simulator trainer interactive",
            ("01290", 8.8, "Interactive bike trainer"));
        Add(Cycle, "Unicycling", "unicycle balance wheel", ("01070", 5.0, "Riding"));

        Add(Gym, "Elliptical", "cross trainer cardio glider machine",
            ("02048", 5.0, "Moderate"),
            ("02049", 9.0, "Vigorous"));
        Add(Gym, "Rowing machine", "row rower indoor ergometer erg cardio",
            ("02071", 5.0, "Under 100 W"),
            ("02072", 7.5, "100–149 W"),
            ("02073", 11.0, "150–199 W"),
            ("02074", 14.0, "200 W or more"));
        Add(Gym, "Stair machine", "stairmaster stepmill stairmill climber treadmill",
            ("02065", 9.3, "Rotating staircase"));
        Add(Gym, "Ski machine", "ski trainer skiing ergometer skierg",
            ("02080", 6.8, "General"),
            ("02082", 10.5, "Double pole · Easy to moderate"),
            ("02084", 18.0, "Double pole · Fast"));
        Add(Gym, "Arm bike", "arm ergometer handcycle upper body seated",
            ("02116", 2.0, "15 W"),
            ("02117", 2.8, "25–30 W"),
            ("02118", 3.5, "45 W"));
        Add(Gym, "Kettlebell swings", "strength conditioning weights", ("02058", 9.8, "Swings"));
        Add(Gym, "Squats & deadlifts", "strength barbell weightlifting resistance", ("02052", 5.0, "With weights"));
        Add(Gym, "Calisthenics", "bodyweight body weight plank pushups situps chinups burpees push-up",
            ("02024", 2.8, "Light · Core exercises"),
            ("02022", 3.8, "Moderate"),
            ("02020", 7.5, "Vigorous"));
        Add(Gym, "Circuit training", "intervals weights stations cross training",
            ("02034", 3.5, "Light"),
            ("02035", 5.0, "Moderate"),
            ("02032", 6.0, "Body weight"),
            ("02040", 7.5, "Hard · Minimal breaks"));
        Add(Gym, "HIIT", "high intensity interval training Tabata cardio",
            ("02210", 7.0, "Moderate effort"),
            ("02214", 11.0, "Vigorous effort"));
        Add(Gym, "Boot camp", "obstacle course bootcamp army", ("02008", 5.0, "Obstacle course"));
        Add(Gym, "Aerobics", "cardio exercise class", ("02000", 7.3, "General"));
        Add(Gym, "Step aerobics", "cardio exercise bench class",
            ("02001", 5.5, "4-inch step"),
            ("02002", 7.3, "6–8 inch step"),
            ("02003", 9.0, "10–12 inch step"));
        Add(Gym, "Jump rope", "skipping jump rope cardio",
            ("15552", 8.3, "Under 100 skips/min"),
            ("15551", 11.8, "100–120 skips/min"),
            ("15550", 12.3, "120–160 skips/min"),
            ("15554", 10.0, "Double unders"));
        Add(Gym, "Stretching", "flexibility warmup cooldown mobility", ("02101", 2.3, "Gentle"));
        Add(Gym, "Tai chi", "tai chi qigong qi gong balance",
            ("15670", 3.3, "General"),
            ("15672", 1.5, "Seated · Light"),
            ("15674", 6.0, "Yang style"));
        Add(Gym, "Stability ball", "exercise ball fitball swiss core",
            ("02112", 2.8, "General"),
            ("02114", 9.5, "High intensity"));
        Add(Gym, "Hula hoop", "hooping waist cardio", ("02230", 5.8, "Hooping"));
        Add(Gym, "Sit-to-stand", "chair squats balance mobility",
            ("02340", 2.8, "6–12 reps/min"),
            ("02344", 4.0, "18–24 reps/min"));
        Add(Gym, "Home workout", "at home fitness video aerobics",
            ("02064", 3.8, "General"),
            ("02140", 2.5, "Video · Light"),
            ("02143", 4.0, "Video · Moderate"),
            ("02145", 6.0, "Video · Vigorous"));
        Add(Gym, "Active video games", "gaming exergame VR virtual reality motion fitness",
            ("22200", 3.0, "Upper body · Easy to moderate"),
            ("22240", 4.0, "Full body · Moderate"),
            ("22320", 7.5, "Full body · Vigorous"),
            ("22360", 9.8, "VR fitness · Vigorous"));

        Add(Dance, "Dance aerobics", "cardio dancing fitness exercise",
            ("02005", 4.8, "Low impact · Moderate"),
            ("02006", 8.0, "High impact · Vigorous"));
        Add(Dance, "Zumba", "latin dance cardio dancing fitness",
            ("02310", 6.5, "Group class"),
            ("02315", 5.5, "Home video"));
        Add(Dance, "Salsa", "latin dance dancing",
            ("03090", 4.8, "With a partner"),
            ("03091", 6.3, "Video workout"));
        Add(Dance, "Ballroom dancing", "waltz foxtrot tango rumba dance",
            ("03040", 3.0, "Slow"),
            ("03030", 5.5, "Fast"),
            ("03038", 11.3, "Competition"));
        Add(Dance, "Ballet", "dance studio dancing rehearsal",
            ("03010", 5.0, "Class or rehearsal"),
            ("03011", 6.3, "Ballet exercises"),
            ("03012", 6.8, "Vigorous performance"));
        Add(Dance, "Jazz dance", "dancing studio", ("03078", 4.5, "General"));
        Add(Dance, "Contemporary dance", "modern dancing nightclub",
            ("03070", 3.8, "General"),
            ("03072", 4.3, "Nightclub"));
        Add(Dance, "Tap dancing", "dance tap shoes", ("03014", 4.8, "Tap steps"));
        Add(Dance, "Square dancing", "country western dance", ("03093", 5.5, "Country style"));
        Add(Dance, "Flamenco", "spanish dancing dance", ("03075", 8.5, "Dancing"));
        Add(Dance, "Folk dance", "line dancing irish polka",
            ("03033", 5.0, "Moderate"),
            ("03031", 9.8, "Vigorous"));

        Add(Sport, "Basketball", "hoops court drills team",
            ("15070", 5.0, "Shooting practice"),
            ("15040", 8.0, "Game"),
            ("15072", 9.3, "Drills"));
        Add(Sport, "Soccer", "football pitch team footy",
            ("15610", 7.0, "Recreational"),
            ("15605", 9.5, "Competitive"),
            ("15615", 3.5, "Walking soccer"));
        Add(Sport, "Futsal", "indoor soccer football court", ("15195", 7.8, "Match"));
        Add(Sport, "American football", "tackle gridiron flag touch team",
            ("15232", 4.0, "Easy · Touch or flag"),
            ("15230", 8.0, "Touch or flag"),
            ("15210", 8.0, "Competitive"));
        Add(Sport, "Baseball & softball", "ball diamond pitch batting fielding",
            ("15620", 5.0, "Playing · Moderate"),
            ("15625", 4.0, "Softball practice"),
            ("15640", 6.0, "Softball pitching"));
        Add(Sport, "Rugby", "touch union team",
            ("15562", 6.3, "Casual touch"),
            ("15560", 8.3, "Competitive union"));
        Add(Sport, "Volleyball", "beach indoor court net team",
            ("15720", 3.0, "Recreational team play"),
            ("15711", 6.0, "Competitive indoor"),
            ("15725", 8.0, "Beach"));
        Add(Sport, "Field hockey", "stick grass team pitch", ("15350", 7.8, "Match"));
        Add(Sport, "Lacrosse", "stick team", ("15460", 8.0, "Playing"));
        Add(Sport, "Cricket", "batting bowling fielding team", ("15150", 4.8, "Playing"));
        Add(Sport, "Handball", "court team", ("15330", 8.0, "Team play"));
        Add(Sport, "Netball", "court ball team", ("15477", 7.0, "Playing"));
        Add(Sport, "Kickball", "team playground", ("15450", 7.0, "Playing"));
        Add(Sport, "Floorball", "indoor hockey stick team", ("15205", 10.5, "Playing"));
        Add(Sport, "Ultimate frisbee", "flying disc team", ("15250", 8.0, "Game"));
        Add(Sport, "Playing catch", "throwing ball baseball football", ("15235", 2.5, "Ball toss"));
        Add(Sport, "Tennis", "racquet racket court",
            ("15675", 6.8, "Moderate"),
            ("15685", 4.5, "Doubles"),
            ("15690", 8.0, "Singles"),
            ("15676", 8.0, "Competitive"),
            ("15695", 5.0, "Hitting practice"));
        Add(Sport, "Table tennis", "ping pong ping-pong table paddle", ("15660", 4.0, "Playing"));
        Add(Sport, "Badminton", "shuttlecock birdie racquet racket",
            ("15030", 5.5, "Social play"),
            ("15020", 7.0, "Competitive"),
            ("15025", 9.0, "Tournament match"));
        Add(Sport, "Squash", "racquet racket court", ("15652", 7.3, "Playing"));
        Add(Sport, "Racquetball", "racketball court",
            ("15530", 7.0, "General"),
            ("15520", 10.0, "Competitive"));
        Add(Sport, "Paddleball", "paddle ball court",
            ("15500", 6.0, "Recreational"),
            ("15490", 10.0, "Competitive"));
        Add(Sport, "Golf", "links course clubs caddy driving range",
            ("15265", 4.3, "Walk · Carry clubs"),
            ("15285", 4.5, "Walk · Pull cart"),
            ("15290", 3.5, "Ride a golf cart"),
            ("15270", 3.5, "Mini golf or range"));
        Add(Sport, "Disc golf", "frisbee golf flying disc", ("15252", 3.8, "Course play"));
        Add(Sport, "Bowling", "tenpin alley lanes pins", ("15092", 3.8, "Indoor alley"));
        Add(Sport, "Billiards", "pool table snooker cue", ("15080", 2.5, "Playing"));
        Add(Sport, "Bocce", "lawn bowling bowls bocci", ("15465", 3.3, "Outdoors"));
        Add(Sport, "Boxing", "punches ring heavy bag sparring",
            ("15110", 5.8, "Punching bag"),
            ("15120", 7.8, "Sparring"),
            ("15100", 12.3, "In the ring"));
        Add(Sport, "Kickboxing", "kick boxing martial arts", ("15457", 7.3, "Training"));
        Add(Sport, "Martial arts", "karate jiu jitsu taekwondo jujitsu muay thai",
            ("15425", 5.3, "Beginner · Slow practice"),
            ("15430", 10.3, "Moderate pace"));
        Add(Sport, "Judo", "martial arts grappling", ("15433", 11.3, "Training"));
        Add(Sport, "Wrestling", "grappling mat", ("15730", 6.0, "Match time only"));
        Add(Sport, "Fencing", "sword epee foil",
            ("15200", 6.0, "General"),
            ("15203", 9.8, "Competitive épée"));
        Add(Sport, "Archery", "bow arrows target", ("15010", 4.3, "Target practice"));
        Add(Sport, "Gymnastics", "floor bars rings beam", ("15300", 3.8, "General"));
        Add(Sport, "Trampoline", "jump bounce jumping",
            ("15700", 6.3, "Recreational"),
            ("15702", 10.3, "Competitive"));
        Add(Sport, "Cheerleading", "cheer stunts gymnastics", ("15138", 6.0, "Competitive gymnastics"));
        Add(Sport, "Skateboarding", "skate board longboard",
            ("15580", 5.0, "Recreational · Moderate"),
            ("15582", 6.0, "Competition · Vigorous"),
            ("15596", 8.3, "Longboard · 10 mph"));
        Add(Sport, "Roller skating", "rollerblading inline in-line skates",
            ("15590", 7.0, "Roller skates"),
            ("15591", 7.5, "Inline · 9 mph"),
            ("15592", 9.8, "Inline · 11 mph"),
            ("15593", 12.3, "Inline · 13–13.6 mph"));
        Add(Sport, "Sports coaching", "coach team practice",
            ("15140", 4.0, "Coaching"),
            ("15142", 8.0, "Playing alongside team"));

        Add(Water, "Swimming", "swim pool laps freestyle crawl backstroke breaststroke butterfly",
            ("18240", 5.8, "Freestyle · Easy laps"),
            ("18230", 9.8, "Freestyle · Fast laps"),
            ("18255", 4.8, "Backstroke · Easy"),
            ("18250", 9.5, "Backstroke · Training"),
            ("18265", 5.3, "Breaststroke · Easy"),
            ("18260", 10.3, "Breaststroke · Training"),
            ("18270", 13.8, "Butterfly"),
            ("18320", 7.0, "Sidestroke"),
            ("18310", 6.0, "Leisure · No laps"));
        Add(Water, "Open water swimming", "swim lake river ocean sea outdoor",
            ("18300", 6.0, "General"),
            ("18285", 10.5, "5 km swim"));
        Add(Water, "Treading water", "swim pool afloat",
            ("18350", 3.5, "Moderate"),
            ("18340", 9.8, "Vigorous"));
        Add(Water, "Water aerobics", "aquafit aqua fitness pool exercise",
            ("18355", 5.5, "General"),
            ("18356", 3.8, "Resistance exercises"),
            ("18358", 7.5, "High intensity"));
        Add(Water, "Water walking", "aqua walk pool",
            ("18367", 2.5, "Slow"),
            ("18368", 4.8, "Moderate"),
            ("18369", 6.8, "Brisk"));
        Add(Water, "Water running", "aqua jogging pool",
            ("18374", 6.5, "30 steps/min"),
            ("18375", 7.5, "40 steps/min"),
            ("18376", 8.5, "50 steps/min"),
            ("18377", 9.8, "60 steps/min"));
        Add(Water, "Water polo", "pool team swim", ("18360", 10.0, "Game"));
        Add(Water, "Diving", "springboard platform pool", ("18090", 3.0, "Platform or board"));
        Add(Water, "Snorkeling", "snorkelling mask fins reef", ("18210", 5.0, "General"));
        Add(Water, "Scuba diving", "scuba underwater diving",
            ("18202", 5.3, "Light"),
            ("18204", 5.8, "Moderate"),
            ("18208", 6.8, "Recreational dive"));
        Add(Water, "Kayaking", "kayak paddle boat",
            ("18100", 5.0, "Moderate"),
            ("18106", 9.0, "Flatwater slalom"),
            ("18104", 13.5, "Racing"));
        Add(Water, "Canoeing", "canoe paddle lake river",
            ("18020", 4.0, "Canoe trip"),
            ("18030", 7.0, "Portage"));
        Add(Water, "Rowing", "oars boat crew sculling",
            ("18070", 3.5, "Leisure"),
            ("18040", 2.8, "2–3.9 mph"),
            ("18050", 5.8, "4–5.9 mph"),
            ("18080", 12.0, "Crew race"));
        Add(Water, "Paddleboarding", "SUP stand up standup board paddle",
            ("18224", 6.5, "General"),
            ("18225", 2.8, "10–19 strokes/min"),
            ("18226", 3.8, "20–29 strokes/min"),
            ("18227", 5.0, "30–39 strokes/min"),
            ("18228", 9.8, "40–49 strokes/min"));
        Add(Water, "Whitewater rafting", "rapids river rafting paddling", ("18370", 5.0, "Paddling rapids"));
        Add(Water, "Surfing", "board waves bodyboarding",
            ("18220", 3.0, "Recreational"),
            ("18221", 6.8, "Paddling out"),
            ("18222", 5.0, "Competition"));
        Add(Water, "Windsurfing", "board sail wind surf",
            ("18380", 5.0, "Cruising · No pumping"),
            ("18390", 14.0, "Racing · Pumping"));
        Add(Water, "Sailing", "yacht sailboat dinghy",
            ("18140", 3.3, "Leisure"),
            ("18142", 2.0, "Dinghy"),
            ("18130", 4.5, "Racing"),
            ("18132", 9.3, "Racing · Hard effort"));
        Add(Water, "Water skiing & wakeboarding", "waterski tow boat", ("18150", 6.0, "On the water"));

        Add(Winter, "Ice skating", "skates rink skate speed skating",
            ("19030", 7.0, "General"),
            ("19020", 5.5, "Up to 9 mph"),
            ("19040", 9.0, "Over 9 mph · Non-racing"),
            ("19050", 13.8, "Speed skating · Race"));
        Add(Winter, "Downhill skiing", "ski alpine resort snow",
            ("19150", 4.3, "Light · Runs only"),
            ("19160", 6.3, "Moderate · Runs only"),
            ("19170", 8.0, "Vigorous · Runs only"),
            ("19146", 9.3, "Slalom"));
        Add(Winter, "Cross-country skiing", "ski nordic xc cross country skate",
            ("19080", 6.8, "Easy · 2.5 mph"),
            ("19090", 8.5, "Moderate · 4–4.9 mph"),
            ("19100", 11.3, "Vigorous · 5–7.9 mph"),
            ("19135", 13.3, "Skate technique"));
        Add(Winter, "Snowboarding", "snowboard mountain board slopes", ("19201", 7.5, "Moderate · Recreational"));
        Add(Winter, "Snowshoeing", "snow shoes hiking",
            ("19190", 5.3, "Moderate"),
            ("19192", 10.0, "Vigorous"));
        Add(Winter, "Sledding", "tobogganing bobsled luge", ("19180", 7.0, "On snow or ice"));
        Add(Winter, "Curling", "rink broom ice curling", ("15170", 4.0, "Playing"));
        Add(Winter, "Broomball", "rink ice team", ("15130", 7.0, "Playing"));
        Add(Winter, "Snowmobiling", "sled snow machine skidoo", ("19200", 3.8, "Moderate · Flat terrain"));
        Add(Winter, "Ice fishing", "angling frozen lake", ("19011", 2.0, "Fishing on ice"));
        Add(Winter, "Dog sledding", "mushing dogsled team", ("19005", 7.5, "Driving the sled"));

        Add(Outdoors, "Rock climbing", "bouldering ascent climbing wall",
            ("15537", 5.8, "Easy to moderate route"),
            ("15535", 7.3, "Difficult ascent"),
            ("15534", 8.8, "Bouldering"),
            ("15540", 5.0, "Rappelling"));
        Add(Outdoors, "Orienteering", "navigation compass map trail", ("15480", 9.0, "Course"));
        Add(Outdoors, "Horseback riding", "horse riding equestrian saddle",
            ("15370", 5.5, "General"),
            ("15400", 3.8, "Walk"),
            ("15390", 5.8, "Trot"),
            ("15395", 7.3, "Canter or gallop"),
            ("15402", 9.0, "Jumping"));
        Add(Outdoors, "Fishing", "angling rod reel river bank boat",
            ("04030", 2.0, "Seated in boat"),
            ("04040", 3.5, "Standing on shore"),
            ("04020", 4.0, "Walking on shore"),
            ("04050", 6.0, "Wading in stream"));
        Add(Outdoors, "Birdwatching", "birding walking nature", ("17085", 2.5, "Walking with stops"));
        Add(Outdoors, "Frisbee", "disc tossing catch", ("15240", 3.0, "Casual throw"));
        Add(Outdoors, "High ropes course", "adventure obstacle climbing", ("15335", 4.0, "Multiple obstacles"));

        Add(Home, "Housecleaning", "housework cleaning chores tidy",
            ("05040", 2.5, "Light tidying"),
            ("05030", 3.3, "Moderate cleaning"),
            ("05020", 3.5, "Major cleanup · Moderate"));
        Add(Home, "Vacuuming", "carpet cleaning hoover floor", ("05043", 3.0, "Moderate"));
        Add(Home, "Mopping", "floor washing cleaning mop",
            ("05023", 2.5, "Light"),
            ("05021", 3.5, "Moderate"));
        Add(Home, "Sweeping", "floor broom cleaning",
            ("05011", 2.3, "Slow"),
            ("05010", 3.3, "Regular"),
            ("05012", 3.8, "Fast"));
        Add(Home, "Scrubbing", "cleaning floors tub bathroom",
            ("05131", 2.0, "Light"),
            ("05130", 3.5, "Moderate"),
            ("05132", 6.5, "Vigorous"));
        Add(Home, "Window washing", "glass cleaning windows", ("05022", 3.3, "Cleaning"));
        Add(Home, "Cooking", "meal prep food preparation kitchen",
            ("05050", 2.0, "Light prep"),
            ("05049", 3.5, "Moderate"));
        Add(Home, "Washing dishes", "washing up dishwashing kitchen cleaning", ("05041", 2.0, "Standing"));
        Add(Home, "Laundry", "washing folding hanging clothes",
            ("05091", 2.0, "Seated folding"),
            ("05090", 2.3, "Light · Standing"),
            ("05092", 4.0, "Moderate"));
        Add(Home, "Grocery shopping", "supermarket cart food groceries", ("05060", 3.3, "Shopping with a 10 lb bag"));
        Add(Home, "Carrying groceries", "shopping bags food",
            ("05054", 3.5, "Level route"),
            ("05056", 5.3, "Upstairs"));
        Add(Home, "Moving furniture", "house move carrying boxes lifting",
            ("05120", 5.8, "Carrying items"),
            ("05150", 9.0, "Carrying upstairs"));
        Add(Home, "Playing with children", "kids family playground",
            ("05175", 3.5, "Moderate · Active time"),
            ("05180", 5.8, "Vigorous · Active time"));
        Add(Home, "Playing with pets", "dog cat animals play fetch",
            ("05192", 2.8, "Light · Active time"),
            ("05193", 4.0, "Moderate · Active time"),
            ("05194", 5.0, "Vigorous · Active time"));
        Add(Home, "Car washing", "auto waxing vehicle cleaning", ("06225", 2.0, "Wash and wax"));
        Add(Home, "Home repair", "diy maintenance fixing renovation",
            ("06126", 2.5, "Light"),
            ("06127", 4.5, "Moderate"),
            ("06128", 6.0, "Vigorous"));
        Add(Home, "Painting", "remodel house decorating walls",
            ("06160", 3.3, "Indoors"),
            ("06150", 5.0, "Outdoors"));
        Add(Home, "Carpentry", "woodworking wood building diy tools",
            ("06040", 3.0, "Workshop"),
            ("06052", 3.8, "Fence building"),
            ("06070", 6.0, "Sawing and drilling · Hard"));
        Add(Home, "Yard work", "yardwork landscaping lawn cleanup",
            ("08260", 2.3, "Light"),
            ("08261", 4.0, "Moderate"),
            ("08262", 6.0, "Vigorous"));
        Add(Home, "Gardening", "garden plants planting flowers",
            ("08066", 2.0, "General"),
            ("08245", 3.8, "Moderate"),
            ("08135", 2.6, "Potting · Light"),
            ("08140", 4.3, "Planting shrubs · Moderate"));
        Add(Home, "Mowing the lawn", "grass lawnmower yard work cutting",
            ("08100", 2.5, "Riding mower"),
            ("08120", 5.0, "Power mower · On foot"),
            ("08110", 6.0, "Manual mower · Vigorous"));
        Add(Home, "Weeding", "garden cultivating yard hoe",
            ("08239", 3.8, "Light to moderate"),
            ("08240", 4.5, "Moderate"),
            ("08241", 5.0, "Hoe · Moderate to hard"));
        Add(Home, "Digging", "spade compost shoveling garden soil",
            ("08045", 3.5, "Light to moderate"),
            ("08050", 5.0, "General"),
            ("08052", 7.3, "Vigorous"));
        Add(Home, "Raking", "yard work leaves lawn", ("08160", 4.0, "Moderate"));
        Add(Home, "Trimming hedges", "pruning shrubs trees yard",
            ("08210", 3.8, "Hand tools"),
            ("08215", 3.3, "Power tools · Moderate"));
        Add(Home, "Chopping wood", "axe splitting logs firewood",
            ("08019", 4.5, "Moderate"),
            ("08020", 6.5, "Vigorous"));
        Add(Home, "Stacking wood", "lumber firewood carrying",
            ("08009", 4.1, "Light to moderate"),
            ("08010", 5.5, "Moderate"));
        Add(Home, "Snow shoveling", "shovelling shovel snow removal clearing driveway",
            ("19252", 5.3, "By hand · Moderate"),
            ("19254", 7.5, "By hand · Vigorous"));
        Add(Home, "Snow blowing", "blower snowblower snow removal clearing driveway", ("19260", 2.5, "Push blower"));

        return result.ToArray();
    }

    internal static ActivityPace? SavedPace(ActivityCheckIn? item)
    {
        if (item?.Energy is not { Method: "met", Met: > 0 } saved) return null;
        var legacy = ExerciseMetCatalog.Find(item.Name);
        return Paces.FirstOrDefault(p => p.Met == saved.Met &&
            (p.Name == item.Name || legacy?.Code == p.Code));
    }

    // Weight is always stored in pounds for compatibility with Windows.
    internal static DiaryActivityEnergy? Estimate(double met, WeightCheckIn weight, double minutes)
    {
        if (!ActivityCheckIn.IsValidDuration(minutes) || !WeightCheckIn.IsValidAmount(weight.Amount, weight.Unit) ||
            weight.AmountIn(WeightUnit.Kilograms) is not (> 0 and <= 1000)) return null;
        var pounds = weight.AmountIn(WeightUnit.Pounds);
        return EnergyBalance.Estimate(met, pounds, minutes) is double kcal
            ? new(Math.Round(kcal, 2), "met", Weight: pounds, Met: met) : null;
    }

    internal static string EnergyLabel(DiaryActivityEnergy? energy)
    {
        if (energy == null) return "Calories unavailable";
        var kind = energy.Method switch
        {
            "met" or "custom-active" => "active · Estimated",
            "manual-active" => "active · Manual",
            "device-active" => "active · Device",
            "manual-total" => "total · Manual",
            _ => "· Type unknown"
        };
        return $"{energy.Calories:N0} kcal {kind}";
    }

    internal static string Summary(IReadOnlyList<WorkoutEntry> entries)
    {
        if (entries.Count == 0) return "No activities recorded.";
        var text = ActivityCheckIn.FormatMinutes(entries.Sum(e => e.Activity.Minutes));
        var known = entries.Select(e => e.ActiveKcal).OfType<double>().ToArray();
        if (known.Length == 0) return text;
        var coverage = known.Length == entries.Count ? "" : $" ({known.Length}/{entries.Count} activities)";
        return $"{text} · {known.Sum():N0} active kcal{coverage}";
    }

    internal static WorkoutEntry[] SimilarWatches(IReadOnlyList<WorkoutEntry> workouts, ActivityCheckIn activity)
    {
        // The user can rename and shorten a linked check-in. Its original sport
        // and measured duration still identify the same recording.
        return workouts.Where(e => e.Key != null && e.Activity.Id != activity.Id && e.Activity.Day == activity.Day &&
            (WorkoutHistory.Similar(activity, e.Name, e.Activity.Minutes) ||
             e.Start is { } start && e.End is { } end && WorkoutHistory.Similar(activity,
                e.Details?.Kind ?? e.Name, Math.Round((end - start).TotalMinutes, 2))))
            .OrderBy(e => Math.Abs(activity.Minutes - e.Activity.Minutes)).ThenBy(e => e.Start)
            .ThenBy(e => e.Activity.Id).ToArray();
    }
}
