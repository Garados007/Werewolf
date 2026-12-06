using Werewolf.User;

namespace Test.Server;

[TestClass]
public class OAuthTokenTest
{
    [TestMethod]
    [DataRow("")]
    [DataRow("AAAA")]
    [DataRow("!!!!")]
    [DataRow("not a token at all")]
    [DataRow("a.b")]
    public void MalformedToken(string token)
    {
        IsFalse(UserController.IsWellFormedToken(token));
    }

    [TestMethod]
    public void WellFormedToken()
    {
        // header {"alg":"none"}, payload {"sub":"x"}, no signature: well-formed, but not valid
        IsTrue(UserController.IsWellFormedToken("eyJhbGciOiJub25lIn0.eyJzdWIiOiJ4In0."));
    }
}
