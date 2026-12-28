Nuerburgring2006
{
  Filter Properties = RoadCourse 2005 SRGrandPrix OWChallenge F1_9902
  Attrition = 30
  TrackName = Nurburgring
  EventName = 08 Nurburgring (02)
  GrandPrixName = 2006 EUROPEAN GRAND PRIX //this must be the same as event name in order to sort circuit info correctly.
  VenueName = F1 99-02 Smooth
  Location = Nuerburg, Germany
  Length = 5.148 km / 3.199 Miles
  TrackType = Permanent Road Course
  Track Record = , 89.468
  HeadlightsRequired = true  // whether headlights are required at night
  TerrainDataFile = ..\Nuerburgring2006.tdf         // terrain file override

// Europe - Nurburgring
// Practice3 = Q1
// Practice4 = Q2
// Qualify.  = Q3  

  GarageDepth = 5.5
  RacePitKPH = 100
  NormalPitKPH = 80
  TestDaystart = 14:00
  Practice1Day = Friday
  Practice1Start = 14:00
  Practice1Duration = 150
  Practice2Day = Friday
  Practice2Start = 14:00
  Practice2Duration = 120
  Practice3Day = Saturday
  Practice3Start = 14:00
  Practice3Duration = 20
  Practice4Day = Saturday
  Practice4Start = 14:25
  Practice4Duration = 15
  QualifyDay = Saturday
  QualifyStart = 14:45
  QualifyDuration = 20
  WarmupDay = Sunday
  WarmupStart = 13:50
  WarmupDuration = 10
  RaceDay = Sunday
  RaceStart = 14:00
  RaceLaps = 60
  RaceTime = 120

  NumStartingLights=5

  SkyBlendSunAngles=(-20.5, -1.0, 11.5, 25.5)

  ShadowMinSunAngle=15.0

  Latitude = 50.33     // degs from Equator (range: -90 to 90, positive is Northern Hemisphere)
  NorthDirection = 280 // the direction of North in degrees (range: 0 to 359)
  RaceDate = 2008 jan. 11.     // default date for the race

  SunriseAmbientRGB = (120,120,110)      
  SunriseDirectionalRGB = (255,248,198)
  SunriseFogRGB = (204,174,240)

  DayAmbientRGB = (80,89,126)
  DayDirectionalRGB = (255,255,255)
  DayFogRGB = (200,211,233)

  SunsetAmbientRGB = (130,130,120)
  SunsetDirectionalRGB = (255,248,198)
  SunsetFogRGB = (204,196,122)

  NightAmbientRGB = (5,10,23)
  NightDirectionalRGB = (30,30,30)
  NightFogRGB = (0,0,0)

///////////////////////////SCORETOWER DATA////////////////////////////////////////////

ScoreboardFont=NUERBURG_SCOREFONT.tga // default is scoreboardfont.bmp
ScoreboardBackground=SCORETOWERBKG.tga // default is scoreboardbkg.bmp

ScoreboardMaxEntries=10 // how many car numbers can be displayed on tower (default is 32)
ScoreboardStartX=0 // x-position in texture to write first car number (default is 0)
ScoreboardStartY=1 // y-position in texture to write first car number (default is 10)
ScoreboardIncX=0 // increment in x-position for each new car number (default is 0)
ScoreboardIncY=43 // increment in y-position for each new car number (default is 16)
ScoreboardScaleX=2.3 // scale multiplier for x (default is 1.0)
ScoreboardScaleY=1.8 // scale multiplier for y (default is 1.0)

//////////////////////////////////////////////////////////////////////////////////////

  SettingsFolder = F1 2006-05-Europe
  SettingsCopy = Nuerburg.SVM 
  SettingsCopy = Grip.SVM
  SettingsAI = Grip.SVM
  Qualify Laptime = 90.035
  Race Laptime = 96.852
  Average rain = 0.35
  Average Rain Intensity = 0.40
  Average Day Temp = 18
}
