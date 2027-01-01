using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ReWindow
{
    // Only numeric run metadata crosses the SQLite boundary. Never select
    // prompts, messages, thread titles, paths, request bodies or credentials.
    internal static class T3Activity
    {
        internal static readonly string FileName=Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".t3","userdata","statev2.sqlite");

        // Prefer pending input over other active jobs. Look up the terminal
        // state only of a run we actually saw active, never replay old jobs.
        const string Query=@"
WITH live AS (
 SELECT r.rowid AS id,
        CASE WHEN EXISTS (
          SELECT 1 FROM orchestration_v2_projection_runtime_requests q
          WHERE q.thread_id=r.thread_id AND q.status='pending'
          AND q.resolved_at IS NULL AND q.created_at>=r.requested_at
        ) THEN 2 ELSE 1 END AS phase,
        CASE lower(r.provider) WHEN 'codex' THEN 1 WHEN 'claude' THEN 2
             WHEN 'claudeagent' THEN 2 WHEN 'gemini' THEN 3 ELSE 0 END AS app,
        CAST(strftime('%s', r.requested_at) AS INTEGER) AS stamp
 FROM orchestration_v2_projection_runs r
 JOIN orchestration_v2_projection_threads t ON t.thread_id=r.thread_id
 WHERE r.status IN ('queued','preparing','starting','running','waiting')
 AND r.completed_at IS NULL AND t.deleted_at IS NULL AND t.archived_at IS NULL
)
SELECT id,phase,app,stamp,(SELECT count(*) FROM live) FROM live
UNION ALL
SELECT rowid,CASE status WHEN 'completed' THEN 3 WHEN 'failed' THEN 4 ELSE 0 END,
       0,CAST(strftime('%s',requested_at) AS INTEGER),0
FROM orchestration_v2_projection_runs WHERE rowid=?1 AND NOT EXISTS(SELECT 1 FROM live)
ORDER BY 2 DESC, 4 DESC, 1 DESC LIMIT 1";
        const string Sqlite="winsqlite3.dll";
        const int ReadOnly=1,Row=100,Done=101;
        static readonly byte[] Command=Encoding.UTF8.GetBytes(Query+"\0");

        [DllImport(Sqlite)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int sqlite3_open_v2(byte[] path,out IntPtr db,int flags,IntPtr vfs);
        [DllImport(Sqlite)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int sqlite3_prepare_v2(IntPtr db,byte[] sql,int size,out IntPtr statement,IntPtr tail);
        [DllImport(Sqlite)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int sqlite3_bind_int64(IntPtr statement,int index,long value);
        [DllImport(Sqlite)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int sqlite3_step(IntPtr statement);
        [DllImport(Sqlite)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern long sqlite3_column_int64(IntPtr statement,int index);
        [DllImport(Sqlite)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int sqlite3_finalize(IntPtr statement);
        [DllImport(Sqlite)] [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int sqlite3_close(IntPtr db);

        // Short-lived, read-only and with SQLite's default zero busy timeout.
        // A busy DB or an unrecognized schema is not evidence of completion.
        public static bool TryRead(string file,long previous,out IslandSignal signal)
        {
            signal=null;
            if(!File.Exists(file)) return false;
            IntPtr db=IntPtr.Zero,stmt=IntPtr.Zero;
            try {
                if(sqlite3_open_v2(Encoding.UTF8.GetBytes(file+"\0"),out db,ReadOnly,IntPtr.Zero)!=0 ||
                   sqlite3_prepare_v2(db,Command,-1,out stmt,IntPtr.Zero)!=0 ||
                   sqlite3_bind_int64(stmt,1,previous)!=0) return false;
                int result=sqlite3_step(stmt);
                if(result==Done) return true;
                if(result!=Row) return false;
                long id=sqlite3_column_int64(stmt,0),phase=sqlite3_column_int64(stmt,1);
                if(phase==0 || (phase>2 && previous==0)) return true;
                long app=sqlite3_column_int64(stmt,2),stamp=sqlite3_column_int64(stmt,3),count=sqlite3_column_int64(stmt,4);
                string label=app==1?"T3 Code · Codex":app==2?"T3 Code · Claude":app==3?"T3 Code · Gemini":"T3 Code";
                if(count>1) label="T3 Code · "+count+" tasks";
                signal=new IslandSignal {Kind=ActivityKind.Ai,SourceId=id,
                    State=phase==1?"start":phase==2?"review":phase==3?"done":"failed",
                    Label=label,StartedUtc=stamp};
                return true;
            } catch(DllNotFoundException) {return false;}
              catch(EntryPointNotFoundException) {return false;}
            finally {
                if(stmt!=IntPtr.Zero) sqlite3_finalize(stmt);
                if(db!=IntPtr.Zero) sqlite3_close(db);
            }
        }
    }
}
