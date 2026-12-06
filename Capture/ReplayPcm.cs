using System.Runtime.InteropServices;

namespace ClipForge.Capture;

// Same s16le encoding, clamp and rounding as the original replay loop.
// Windows x64 is little endian; the explicit fallback preserves the wire format.
internal static class ReplayPcm
{
    private static short ConvertSample(float sample)=>(short)(Math.Clamp(sample,-0.98f,0.98f)*32767f);
    internal static void PackStereo(ReadOnlySpan<float> samples,Span<byte> output)
    {
        if(BitConverter.IsLittleEndian)
        {
            var dest=MemoryMarshal.Cast<byte,short>(output);
            for(int i=0;i<samples.Length;i++)dest[i]=ConvertSample(samples[i]);
        }
        else
            for(int i=0;i<samples.Length;i++)
                System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(output.Slice(i*2,2),ConvertSample(samples[i]));
    }

    internal static void PackMulti(float[][] tracks,Span<byte> output,float gameVolume,float micVolume)
    {
        ReadOnlySpan<float> a=tracks[0],b=tracks[1],c=tracks[2],d=tracks[3];
        if(BitConverter.IsLittleEndian)
        {
            var dest=MemoryMarshal.Cast<byte,short>(output);
            for(int s=0,j=0;s<a.Length;s+=2,j+=8)
            {
                dest[j]=ConvertSample(a[s]*gameVolume);
                dest[j+1]=ConvertSample(a[s+1]*gameVolume);
                dest[j+2]=ConvertSample(b[s]*gameVolume);
                dest[j+3]=ConvertSample(b[s+1]*gameVolume);
                dest[j+4]=ConvertSample(c[s]*gameVolume);
                dest[j+5]=ConvertSample(c[s+1]*gameVolume);
                dest[j+6]=ConvertSample(d[s]*micVolume);
                dest[j+7]=ConvertSample(d[s+1]*micVolume);
            }
        }
        else
        {
            for(int s=0,j=0;s<a.Length;s+=2,j+=16)
                for(int t=0;t<4;t++)
                    for(int side=0;side<2;side++)
                        System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(output.Slice(j+t*4+side*2,2),ConvertSample(tracks[t][s+side]*(t==3?micVolume:gameVolume)));
        }
    }
}
