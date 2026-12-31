using System;using System.Collections.Generic;using System.IO;using System.Linq;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Audio.Models;using Ciribob.DCS.SimpleRadio.Standalone.Common.Audio.Providers;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Audio.Utility;using Ciribob.DCS.SimpleRadio.Standalone.Common.Audio.Opus.Core;
using Ciribob.DCS.SimpleRadio.Standalone.Common.Models.Player;using Ciribob.DCS.SimpleRadio.Standalone.Common.Network.Singletons;using Ciribob.DCS.SimpleRadio.Standalone.Common.Settings;
const int R=48000,N=1920;
GlobalSettingsStore.Path=args[1]+"/cfg"+args[0]+"/";Directory.CreateDirectory(args[1]+"/cfg"+args[0]);
var ps=GlobalSettingsStore.Instance.ProfileSettingsStore;
float[] Load(string f){var b=File.ReadAllBytes(f);var o=new float[b.Length/2];for(int i=0;i<o.Length;i++)o[i]=BitConverter.ToInt16(b,i*2)/32768f;return o;}
string Lv(float[] x,double a,double b){var p=new List<double>();for(int i=(int)(a*R);i+960<=(int)(b*R)&&i+960<=x.Length;i+=960){double e=0;for(int k=0;k<960;k++)e+=x[i+k]*x[i+k];p.Add(e/960);}var m=p.Max()/100;return Math.Round(10*Math.Log10(p.Where(q=>q>m).Average()+1e-12)).ToString();}
float[] Run(string name,float[] x,int[] radios){
 var guid="guid-"+name+"0000000000000000";ConnectedClientsSingleton.Instance.Clients[guid]=new SRClientBase{ClientGuid=guid,Name=name};
 var p=new ClientAudioProvider();var enc=OpusEncoder.Create(R,1,Ciribob.DCS.SimpleRadio.Standalone.Common.Audio.Opus.Application.Voip);
 var o=new List<float>();ulong n=1;var mx=radios.Select(r=>{var m=new RadioMixingProvider(NAudio.Wave.WaveFormat.CreateIeeeFloatWaveFormat(R,2),r);m.AddMixerInput(p);return m;}).ToArray();var bf=new float[2*N];
 for(int i=0;i+N<=x.Length;i+=N,n++){
  var pcm=new short[N];for(int k=0;k<N;k++)pcm[k]=(short)(Math.Clamp(x[i+k],-1,1)*32767);
  var bytes=new byte[N*2];Buffer.BlockCopy(pcm,0,bytes,0,bytes.Length);
  var e=enc.Encode(bytes,bytes.Length,out var len);var pk=e.Take(len).ToArray();
  foreach(var r in radios)p.AddClientAudioSamples(new ClientAudio{EncodedAudio=pk,ClientGuid=guid,OriginalClientGuid=guid,ReceivedRadio=r,Frequency=100e6,Modulation=0,Volume=1,Decryptable=true,PacketNumber=n,Ambient=new Ambient()});
  for(int q=0;q<radios.Length;q++){Array.Clear(bf);mx[q].Read(bf,0,2*N);if(q==0)for(int k=0;k<N;k++)o.Add(bf[2*k]);}
 }
 return o.ToArray();}
foreach(var k in new[]{ProfileSettingsKeys.RadioRxEffects_Start,ProfileSettingsKeys.RadioRxEffects_End})ps.SetClientSettingBool(k,false);
foreach(var fx in new[]{float.Parse(args[0])}){
 ps.SetClientSettingFloat(ProfileSettingsKeys.RadioEffectsRatio,fx);ps.SetClientSettingBool(ProfileSettingsKeys.RadioBackgroundNoiseEffect,false);
 foreach(var mode in new[]{"speex","new","known","trim","two"}){
  VoiceLevels.HeadroomDb=mode=="trim"?10*fx:0;VoiceLevels.IsEnabled=mode!="speex";
  if(mode=="new"||mode=="two")VoiceLevels.Voices.Clear();
  foreach(var f in Directory.GetFiles(args[1],"in-*.s16").OrderBy(f=>f)){var nm=Path.GetFileNameWithoutExtension(f)[3..];
   if(mode=="trim")VoiceLevels.Get(nm).TrimDb=nm[0]=='a'?10:nm[0]=='b'?-10:0;
   var y=Run(nm,Load(f),mode=="two"?new[]{3,4}:new[]{3});Console.WriteLine($"effet {fx} {mode} {nm}: "+string.Join(" ",new[]{(0,.5),(.5,1.0),(1.0,2.0),(2.0,4.0)}.Select(w=>Lv(y,w.Item1,w.Item2))));
   if(mode=="new"&&fx==0)Console.WriteLine($"{nm} level {VoiceLevels.Get(nm).LevelDb}");
  }
  foreach(var v in VoiceLevels.Voices.Values)v.TrimDb=0;
 }}
