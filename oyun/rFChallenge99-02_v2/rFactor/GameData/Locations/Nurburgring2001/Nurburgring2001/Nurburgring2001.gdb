Nurburgring2001
{
  Filter Properties = RoadCourse 2005 SRGrandPrix OWChallenge F1_9902
  Attrition = 30
  TrackName = Nurburgring 
  EventName = 08 Nurburgring (99-01)
  GrandPrixName = Nurburgring GP //this must be the same as event name in order to sort circuit info correctly.
  VenueName = F1 99-02 Smooth
  Location = Nuerburg, Germany
  Length = 5.148 km / 3.199 Miles
  TrackType = Permanent Road Course
  Track Record = , 89.468
  HeadlightsRequired = true  // whether headlights are required at night
  TerrainDataFile = ..\Nurburgring2001.tdf         // terrain file override

  GarageDepth = 5.5
  TestDaystart = 12:00
  Practice1Start = 11:00
  Practice2Start = 14:00
  Practice3Start = 11:00
  QualifyStart = 14:00
  RaceStart = 14:00
  RaceLaps = 60

  NumStartingLights=5

  SkyBlendSunAngles=(-20.5, -1.0, 11.5, 25.5)

  ShadowMinSunAngle=15.0

  Latitude = 50.33     // degs from Equator (range: -90 to 90, positive is Northern Hemisphere)
  NorthDirection = 280 // the direction of North in degrees (range: 0 to 359)
  RaceDate = May 7     // default date for the race

  SunriseAmbientRGB = (120,120,110)      
  SunriseDirectionalRGB = (255,248,198)
  SunriseFogRGB = (204,174,240)

  DayAmbientRGB = (80,89,126)
  DayDirectionalRGB = (255,255,255)
  DayFogRGB = (203,214,236)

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

  SettingsFolder = Nurburg01
  SettingsCopy = Grip.svm
  SettingsCopy = Nurburg01.svm
  SettingsAI = Nurburg01.svm
  Qualify Laptime = 77.00
  Race Laptime = 79.00
  Average rain = 0.35
  Average Rain Intensity = 0.40
  Average Day Temp = 18
}
