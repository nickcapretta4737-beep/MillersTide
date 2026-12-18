using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace MillersTide;

// The distant breaker has its own moving lip, water falling from it,
// fine wind-blown spray and a low bank of mist at the impact line.
internal sealed class TideMenuBreakers : IDisposable
{
    private const float Aspect = 16f/9f;
    private const int Columns = 257, Rows = 13, Mist = 220, Falling = 620, Airborne = 1500, Stars = 150;
    private const int Sheet = Columns * Rows;
    private const int Specks = Mist + Falling + Airborne + Stars;
    private const int Count = Sheet + (Specks + 3) * 4;
    private readonly Vector3[] vertices = new Vector3[Count];
    private readonly Color32[] colors = new Color32[Count];
    private readonly Vector2[] uv = new Vector2[Count];
    private readonly Spray[] seeds = new Spray[Specks];
    private readonly Mesh mesh;
    private readonly Material material;
    private readonly Texture2D mist;
    private readonly Color water, lit, white, shadow;
    private float last = -1f;

    // Height of the breaking lip, sampled from the outline of the far horizon.
    private static readonly float[] Profile =
    {
        .628f,.622f,.611f,.606f,.594f,.584f,.573f,.556f,.537f,.519f,.491f,
        .46f,.405f,.373f,.35f,.299f,.266f,.214f,.155f,.123f,.065f
    };

    private readonly struct Spray
    {
        public readonly float U, Phase, Speed, Size, Drift;
        internal Spray(System.Random r)
        {
            float Next() => (float)r.NextDouble();
            U = Next(); Phase = Next(); Speed = .6f + Next(); Size = Next(); Drift = Next() - .5f;
        }
    }

    internal TideMenuBreakers(Transform parent, int layer)
    {
        try
        {
            bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            Color Tint(float r, float g, float b) => linear ? new Color(r,g,b).linear : new Color(r,g,b);
            water = Tint(.02f,.36f,.48f);
            lit = Tint(.34f,.78f,.93f);
            white = Tint(.86f,.95f,1f);
            shadow = Tint(.005f,.01f,.028f);
            var random = new System.Random(3546);
            for (int i=0;i<Specks;i++) seeds[i] = new Spray(random);

            // A soft, irregular droplet cross section shared by the spray and mist.
            const int side = 64;
            var pixels = new Color32[side * side];
            for (int i=0;i<pixels.Length;i++)
            {
                float x = (i % side - 31.5f)/31.5f, y = (i / side - 31.5f)/31.5f;
                float a = Mathf.Max(0f, 1f - x*x - y*y);
                float fade = a*a*a * (.4f + .6f * Mathf.PerlinNoise(x*5f+10f, y*5f+11f));
                if (x*x + y*y < .008f) fade = 1f;
                pixels[i] = new Color(1,1,1,fade);
            }
            mist = new Texture2D(side,side,TextureFormat.RGBA32,false)
                { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            mist.SetPixels32(pixels);
            mist.Apply(false,true);
            int[] indices = new int[((Columns-1)*(Rows-1) + Specks + 3)*6];
            int k=0;
            void Quad(int a,int b,int c,int d)
            {
                indices[k++]=a; indices[k++]=b; indices[k++]=c;
                indices[k++]=c; indices[k++]=d; indices[k++]=a;
            }
            for (int i=0; i<Sheet; i++)
            {
                uv[i]=new Vector2(.5f,.5f);
                if (i%Rows < Rows-1 && i<Sheet-Rows) Quad(i,i+1,i+1+Rows,i+Rows);
            }
            for (int i=Sheet;i<Count;i+=4)
            {
                Quad(i,i+1,i+2,i+3);
                uv[i]=Vector2.zero; uv[i+1]=Vector2.up; uv[i+2]=Vector2.one; uv[i+3]=Vector2.right;
            }
            mesh = new Mesh {name="Breaking wave and spray", hideFlags=HideFlags.HideAndDontSave};
            mesh.MarkDynamic();
            mesh.vertices=vertices;
            mesh.uv=uv;
            mesh.triangles=indices;
            mesh.bounds=new Bounds(Vector3.forward*15f, new Vector3(120f,64f,45f));
            material = TideSkyClouds.MakeMaterial(Shader.Find("Sprites/Default"),mist,2978);
            GameObject obj = new("Miller's Tide spindrift") { layer=layer, hideFlags=HideFlags.HideAndDontSave };
            obj.transform.SetParent(parent,false);
            TideMenuScene.Attach(obj,mesh,material);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private static Vector3 Point(float u,float top,float depth) => new((u-.5f)*Aspect*depth,(.5f-top)*depth,depth);

    private static float Lip(float u,float time)
    {
        float x = 20f * Mathf.Clamp01(1f-Mathf.Abs(1f-u));
        int i=Mathf.Min(19,(int)x);
        float baseHeight = Mathf.Lerp(Profile[i],Profile[i+1],x-i);
        return baseHeight + (.64f-baseHeight)*(.042f*Mathf.Sin(14f*u-1.06f*time) +
            .018f*Mathf.Sin(49f*u+1.6f*time) + .009f*Mathf.Cos(133f*u-2.84f*time));
    }

    private void LipSurface(float time)
    {
        for (int col=0; col<Columns; col++)
        {
            float u=.12f+1.45f*col/(Columns-1);
            float top=Lip(u,time);
            float h=.64f-top;
            float rush=.5f+.5f*Mathf.Sin(62f*u-3.1f*time);
            float z=26f-15f*h;
            for (int row=0;row<Rows;row++)
            {
                // Motion through a plunging arc, curling forward then accelerating down.
                float t=row/(Rows-1f);
                float roll=t*3.15f;
                float reach=(1f-Mathf.Cos(roll))*.46f;
                float depth=z-h*reach;
                float y=top+h*(.015f-.089f*Mathf.Sin(roll)+.36f*t*t*t);
                int idx=col*Rows+row;
                vertices[idx]=Point(u-.009f*h*t,y,depth);
                Color c=Color.Lerp(water,lit,Mathf.Clamp01((.78f-t)*1.8f));
                float fizz = Mathf.Clamp01(1f-Mathf.Abs(t-.33f)*6f);
                c=Color.Lerp(c,white,fizz*(.45f+.53f*rush));
                c.a=Mathf.Sin(t*Mathf.PI)*(.15f+.28f*fizz)*(.35f+.65f*rush)*Mathf.Clamp01(h*10f);
                colors[idx]=c;
            }
        }
    }

    private void Puff(int n, Vector3 center, float radius, float height, float lean, Color color, float opacity)
    {
        int i=Sheet+4*n;
        Vector3 side=Vector3.right*radius;
        Vector3 up=new(lean,height,0f);
        vertices[i]=center-side-up; vertices[i+1]=center-side+up;
        vertices[i+2]=center+side+up; vertices[i+3]=center+side-up;
        color.a=opacity;
        colors[i]=colors[i+1]=colors[i+2]=colors[i+3]=(Color32)color;
    }

    internal void Tick(float time)
    {
        if (time>=last && time-last<.025f) return;
        last=time;
        LipSurface(time);
        for(int i=0;i<Specks;i++)
        {
            ref readonly var p=ref seeds[i];
            float u=.17f+1.29f*p.U;
            if(i<Mist)
            {
                float a=Mathf.Repeat(time*p.Speed*.12f+p.Phase,1f);
                float top=.63f-.039f*a+.022f*p.Drift;
                Puff(i,Point(u-.056f*a,top,13f),1.1f,.16f+.55f*a,.1f,white,
                    Mathf.Sin(Mathf.PI*a)*(.08f+.16f*p.Size));
            }
            else if(i<Mist+Falling+Airborne)
            {
                bool fall=i<Mist+Falling;
                float age=Mathf.Repeat(time*p.Speed*(fall?.29f:.54f)+p.Phase,1f);
                float lip=Lip(u,time-age*(fall?2f:1.4f));
                float h=.64f-lip;
                float z=25.7f-15f*h;
                float alpha=Mathf.Sin(age*Mathf.PI)*Mathf.Clamp01(12f*h);
                float scale=h*z;
                if(fall)
                {
                    var pos=Point(u,lip,z);
                    pos+=new Vector3(-.13f*age, -.92f*age*age, -.16f*age)*(scale*(.5f+.5f*p.Size));
                    Puff(i,pos,scale*(.002f+.011f*p.Size),scale*(.008f+.14f*age),scale*.016f*age,
                        white,alpha*(.12f+.26f*p.Size));
                }
                else
                {
                    // Ballistic droplets and fine air entrainment lifted over the crest.
                    float breeze=.14f+p.Size*.19f;
                    var pos=Point(u,lip,z);
                    pos+=scale*new Vector3(-breeze*age,age*(.24f+p.Size*.41f-.77f*age),-.15f*age);
                    bool fog=i%5==0;
                    float radius=scale*(fog?.026f+.084f*age:.0012f+.0048f*p.Size);
                    Puff(i,pos,radius,radius*(fog?1f:1.45f),-radius*.6f,white,alpha*(fog?.16f:.85f));
                }
            }
            else
            {
                float x=.27f+p.U*.62f;
                float top=(.5f+p.Drift)*Mathf.Max(0f,Lip(x,time)-.11f);
                float flicker=Mathf.Sin(time*p.Speed*1.4f+6.28f*p.Phase);
                float size=.042f+.11f*p.Size;
                Puff(i,Point(x,top,31f),size,size,0,white,
                    (x-.49f)*(x-.49f)*Aspect*Aspect+(top-.24f)*(top-.24f)<.009f ? 0f : .25f+.24f*flicker);
            }
        }
        // Contact shadows on the black shelf match the boots of the menu mannequin.
        Puff(Specks,Point(.691f,.916f,3.15f),1.19f,.167f,.06f,shadow,.7f);
        Puff(Specks+1,Point(.612f,.897f,3.15f),.386f,.088f,0,shadow,.98f);
        Puff(Specks+2,Point(.702f,.926f,3.15f),.385f,.09f,0,shadow,.98f);
        mesh.SetVertices(vertices,0,Count,MeshUpdateFlags.DontRecalculateBounds);
        mesh.SetColors(colors,0,Count,MeshUpdateFlags.DontRecalculateBounds);
    }

    public void Dispose()
    {
        Object.Destroy(material);
        Object.Destroy(mesh);
        Object.Destroy(mist);
    }
}
