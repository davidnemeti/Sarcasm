#region License
/*
    This file is part of Sarcasm.

    Copyright 2012-2013 Dávid Németi

    Sarcasm is free software: you can redistribute it and/or modify
    it under the terms of the GNU Lesser General Public License as published by
    the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    Sarcasm is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU Lesser General Public License for more details.

    You should have received a copy of the GNU Lesser General Public License
    along with Sarcasm.  If not, see <http://www.gnu.org/licenses/>.
*/
#endregion

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Sarcasm.Utility;

namespace Sarcasm.UnitTest
{
    [TestClass]
    public class UtilTest
    {
        protected const string category = "UtilTest";

        #region Inheritance distance

        private interface IShape { }
        private interface INamed { }
        private interface INamedShape : IShape, INamed { }
        private class Shape : IShape { }
        private class Circle : Shape, INamed { }
        private class UnitCircle : Circle { }

        [TestMethod]
        [TestCategory(category)]
        public void GetInheritanceDistance_OfTypes()
        {
            // NOTE: every distance is asked for twice, because the distance of two types is calculated only once, then it is taken from a cache
            for (int round = 0; round < 2; round++)
            {
                AssertInheritanceDistance(0, typeof(Circle), typeof(Circle));
                AssertInheritanceDistance(1, typeof(Shape), typeof(Circle));
                AssertInheritanceDistance(2, typeof(Shape), typeof(UnitCircle));
                AssertInheritanceDistance(3, typeof(object), typeof(UnitCircle));

                AssertInheritanceDistance(1, typeof(INamed), typeof(Circle));
                AssertInheritanceDistance(1, typeof(IShape), typeof(Shape));
                AssertInheritanceDistance(2, typeof(IShape), typeof(Circle));       // through the base type
                AssertInheritanceDistance(1, typeof(IShape), typeof(INamedShape));
                AssertInheritanceDistance(1, typeof(INamed), typeof(INamedShape));

                AssertInheritanceDistance(null, typeof(Circle), typeof(Shape));     // the other way around
                AssertInheritanceDistance(null, typeof(INamed), typeof(Shape));
                AssertInheritanceDistance(null, typeof(string), typeof(Circle));
                AssertInheritanceDistance(null, typeof(Shape), (Type)null);

                Assert.AreEqual((int?)1, typeof(Shape).GetInheritanceDistance(new Circle()));
            }

            Assert.ThrowsException<ArgumentNullException>(() => ((Type)null).GetInheritanceDistance(typeof(Circle)));
        }

        private static void AssertInheritanceDistance(int? expectedDistance, Type ancestor, Type descendant)
        {
            Assert.AreEqual(expectedDistance, ancestor.GetInheritanceDistance(descendant), string.Format("Distance of '{0}' from '{1}'", descendant, ancestor));
        }

        #endregion

        #region Hash code of multiple items

        [TestMethod]
        [TestCategory(category)]
        public void GetHashCodeMulti_OfTwoOrThreeItems_IsTheSameAsOfTheGeneralOverload()
        {
            object obj = new object();
            string text = "text";

            // NOTE: an array is passed to the general overload, the others get the items themselves (they calculate without allocating anything)
            Assert.AreEqual(Util.GetHashCodeMulti(new object[] { text, 5 }), Util.GetHashCodeMulti(text, 5));
            Assert.AreEqual(Util.GetHashCodeMulti(new object[] { 5, text }), Util.GetHashCodeMulti(5, text));
            Assert.AreEqual(Util.GetHashCodeMulti(new object[] { null, int.MaxValue }), Util.GetHashCodeMulti((string)null, int.MaxValue));

            Assert.AreEqual(Util.GetHashCodeMulti(new object[] { obj, text, -7 }), Util.GetHashCodeMulti(obj, text, -7));
            Assert.AreEqual(Util.GetHashCodeMulti(new object[] { int.MaxValue, int.MinValue, null }), Util.GetHashCodeMulti(int.MaxValue, int.MinValue, (object)null));

            Assert.AreNotEqual(Util.GetHashCodeMulti(text, 5), Util.GetHashCodeMulti(text, 6));
        }

        #endregion
    }
}
